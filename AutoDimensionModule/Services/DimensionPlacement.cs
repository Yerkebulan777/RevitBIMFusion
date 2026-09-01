using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ Perpendicular);

internal readonly record struct DimensionPlacementRequest(Line Line, IReadOnlyList<long> Ids, DimensionType Type, TextLayoutChainAxes Layout);

// Dimension placement: внешний seam Place (порядок + TryCreate + Text layout).
// TX, Policy.Apply, Session seed, debug — у координатора. Plan — внутренний tes-linked seam.
internal static class DimensionPlacement
{
    private sealed record Batch(IReadOnlyList<DimensionLine> Perimeter, IReadOnlyList<DimensionLine> Rooms, IReadOnlyList<DimensionPlacementRequest> Requests);

    internal static void Place(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<ContourLine> perimeterLines,
        IReadOnlyList<RoomLine> roomLines)
    {
        Batch batch = Build(perimeterLines, roomLines);
        var layoutSegments = new List<TextLayoutSegment>();
        var handles = new List<DimensionSegment?>();

        foreach (DimensionLine placement in DimensionPlacer.Plan(batch.Perimeter, batch.Rooms))
        {
            DimensionPlacementRequest request = batch.Requests[placement.SourceIndex];

            Dimension? dimension = PlanLineDimensioner.TryCreate(view, request.Line, request.Ids, request.Type);

            if (dimension is not null)
            {
                layoutSegments.Clear();
                handles.Clear();

                if (DimensionTextPositions.TryReadLayoutSegments(dimension, layoutSegments, handles))
                {
                    layout.Place(dimension, request.Layout, layoutSegments, handles);
                }
            }
        }
    }

    private static Batch Build(IReadOnlyList<ContourLine> perimeterLines, IReadOnlyList<RoomLine> roomLines)
    {
        var roomPlacements = new List<DimensionLine>(roomLines.Count);
        var perimeterPlacements = new List<DimensionLine>(perimeterLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        int index = 0;
        foreach (ContourLine contourLine in perimeterLines)
        {
            XYZ direction = contourLine.Geometry.Direction;
            DimensionType dimensionType = ForDirection(direction);
            XYZ planarDirection = new(direction.X, direction.Y, 0);
            perimeterPlacements.Add(new DimensionLine(
                planarDirection,
                contourLine.Geometry.Length,
                contourLine.BoundElementIds,
                index));
            requests.Add(new DimensionPlacementRequest(
                contourLine.Geometry,
                contourLine.DimensionElementIds,
                dimensionType,
                new TextLayoutChainAxes(direction, contourLine.OutwardNormal)));
            index++;
        }

        foreach (RoomLine roomLine in roomLines)
        {
            if (TryBuildDimensionLine(roomLine) is not Line dimLine)
            {
                continue;
            }

            XYZ direction = dimLine.Direction;
            DimensionType dimensionType = ForDirection(direction);
            XYZ planarDirection = new(direction.X, direction.Y, 0);
            roomPlacements.Add(new DimensionLine(
                planarDirection,
                roomLine.AlongMax - roomLine.AlongMin,
                RoomLineDimensionIdCollector.CollectBoundElementIds(roomLine),
                index));
            requests.Add(new DimensionPlacementRequest(
                dimLine,
                roomLine.DimensionElementIds,
                dimensionType,
                new TextLayoutChainAxes(direction, roomLine.Perpendicular)));
            index++;
        }

        return new Batch(perimeterPlacements, roomPlacements, requests);
    }

    private static DimensionType ForDirection(XYZ direction)
        => DimensionPlacer.IsHorizontal(direction)
            ? PlanDimensionSettings.HorizontalType
            : PlanDimensionSettings.VerticalType;

    // Продольные пределы финальные: локальный merge (02), дотяг до стен (03), общий merge (06).
    private static Line? TryBuildDimensionLine(RoomLine line)
    {
        double span = line.AlongMax - line.AlongMin;
        if (span < 1e-9)
        {
            return null;
        }

        return CanonicalLineBuilder.Build(
            line.Direction,
            line.Perpendicular,
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            PlanDimensionSettings.CutZ);
    }
}
