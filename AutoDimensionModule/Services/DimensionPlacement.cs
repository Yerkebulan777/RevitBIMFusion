using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextLayoutContext(XYZ Along, XYZ Perpendicular, DimensionTextChainKind Kind);

internal readonly record struct DimensionPlacementRequest(Line Line, IReadOnlyList<long> Ids, DimensionType Type, DimensionTextLayoutContext Layout);

// Dimension placement: внешний seam Place (порядок + TryCreate + Text layout).
// TX, Cleaner, Session seed, debug — у координатора. Plan — внутренний tes-linked seam.
internal static class DimensionPlacement
{
    private sealed record Batch(
        IReadOnlyList<DimensionPlacementLine> Perimeter,
        IReadOnlyList<DimensionPlacementLine> Rooms,
        IReadOnlyList<DimensionPlacementRequest> Requests);

    internal static void Place(
        View view,
        DimensionTextLayoutSession layout,
        ILogger? logger,
        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines,
        IReadOnlyList<RoomLine> roomLines,
        PlanDimensionOptions options,
        double cutZ)
    {
        Batch batch = Build(perimeterLines, roomLines, options, cutZ);
        var layoutSegments = new List<DimensionTextLayoutSegment>();
        var handles = new List<DimensionSegment?>();
        foreach (DimensionPlacementLine placement in DimensionPlacer.Plan(batch.Perimeter, batch.Rooms))
        {
            DimensionPlacementRequest request = batch.Requests[placement.SourceIndex];
            Dimension? dimension = PlanLineDimensioner.TryCreate(
                view, request.Line, request.Ids, request.Type, logger);
            if (dimension is null)
            {
                continue;
            }

            layoutSegments.Clear();
            handles.Clear();
            if (!DimensionTextPositions.TryReadLayoutSegments(dimension, layoutSegments, handles, cutZ))
            {
                continue;
            }

            layout.Place(dimension, request.Layout, layoutSegments, handles);
        }
    }

    private static Batch Build(
        IReadOnlyList<PerimeterContour.ContourLine> perimeterLines,
        IReadOnlyList<RoomLine> roomLines,
        PlanDimensionOptions options,
        double cutZ)
    {
        var perimeterPlacements = new List<DimensionPlacementLine>(perimeterLines.Count);
        var roomPlacements = new List<DimensionPlacementLine>(roomLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        int index = 0;
        foreach (PerimeterContour.ContourLine contourLine in perimeterLines)
        {
            XYZ direction = contourLine.Geometry.Direction;
            DimensionType dimensionType = options.ForDirection(direction);
            XYZ planarDirection = new(direction.X, direction.Y, 0);
            perimeterPlacements.Add(new DimensionPlacementLine(
                planarDirection,
                contourLine.Geometry.Length,
                contourLine.BoundElementIds,
                index));
            requests.Add(new DimensionPlacementRequest(
                contourLine.Geometry,
                contourLine.DimensionElementIds,
                dimensionType,
                new DimensionTextLayoutContext(
                    direction,
                    contourLine.OutwardNormal,
                    DimensionTextChainKind.Perimeter)));
            index++;
        }

        foreach (RoomLine roomLine in roomLines)
        {
            if (!TryBuildDimensionLine(roomLine, cutZ, out Line? dimLine) || dimLine is null)
            {
                continue;
            }

            XYZ direction = dimLine.Direction;
            DimensionType dimensionType = options.ForDirection(direction);
            XYZ planarDirection = new(direction.X, direction.Y, 0);
            roomPlacements.Add(new DimensionPlacementLine(
                planarDirection,
                roomLine.AlongMax - roomLine.AlongMin,
                RoomLineDimensionIdCollector.CollectBoundElementIds(roomLine),
                index));
            requests.Add(new DimensionPlacementRequest(
                dimLine,
                roomLine.DimensionElementIds,
                dimensionType,
                new DimensionTextLayoutContext(
                    direction,
                    roomLine.Perpendicular,
                    DimensionTextChainKind.Room)));
            index++;
        }

        return new Batch(perimeterPlacements, roomPlacements, requests);
    }

    // Продольные пределы финальные: локальный merge (02), дотяг до стен (03), общий merge (06).
    private static bool TryBuildDimensionLine(RoomLine line, double cutZ, out Line? dimLine)
    {
        dimLine = null;

        double span = line.AlongMax - line.AlongMin;
        if (span < 1e-9)
        {
            return false;
        }

        dimLine = CanonicalLineBuilder.Build(
            line.Direction,
            line.Perpendicular,
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            cutZ);
        return true;
    }
}
