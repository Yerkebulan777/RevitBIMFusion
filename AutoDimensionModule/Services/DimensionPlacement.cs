using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ Perpendicular);

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    IReadOnlyList<long> Ids,
    DimensionType Type,
    TextLayoutChainAxes Layout,
    double OffsetFt,
    Line DimensionLine);

// TX, Policy.Apply, Session seed, debug — у координатора. Create только TryCreate; snapshot/solve/Apply — сессия.
internal static class DimensionPlacement
{
    private sealed record PlacementCandidate(XYZ Direction, double Length, IReadOnlyList<long> BoundElementIds, int RequestIndex);

    private sealed record Batch(IReadOnlyList<PlacementCandidate> Perimeter, IReadOnlyList<PlacementCandidate> Rooms, IReadOnlyList<DimensionPlacementRequest> Requests);

    internal static void CreateDimensionsInOrder(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<ContourLine> perimeterLines,
        IReadOnlyList<RoomLine> roomLines)
    {
        Batch batch = Build(perimeterLines, roomLines);
        var perimeter = new List<PlacementCandidate>(batch.Perimeter);
        var horizontal = new List<PlacementCandidate>();
        var vertical = new List<PlacementCandidate>();

        SortByBoundDensity(perimeter);
        foreach (PlacementCandidate room in batch.Rooms)
        {
            if (IsHorizontal(room.Direction))
            {
                horizontal.Add(room);
            }
            else
            {
                vertical.Add(room);
            }
        }

        SortByBoundDensity(horizontal);
        SortByBoundDensity(vertical);

        using var cache = new PlanLineDimensioner.GeometryCache();
        foreach (PlacementCandidate placement in perimeter.Concat(horizontal).Concat(vertical))
        {
            DimensionPlacementRequest request = batch.Requests[placement.RequestIndex];
            if (PlanLineDimensioner.TryCreate(view, request, cache) is Dimension dimension)
            {
                layout.Remember(dimension, request.Layout);
            }
        }
    }

    private static Batch Build(IReadOnlyList<ContourLine> perimeterLines, IReadOnlyList<RoomLine> roomLines)
    {
        var roomPlacements = new List<PlacementCandidate>(roomLines.Count);
        var perimeterPlacements = new List<PlacementCandidate>(perimeterLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        int index = 0;
        foreach (ContourLine contourLine in perimeterLines)
        {
            XYZ direction = contourLine.Geometry.Direction;
            DimensionType dimensionType = ForDirection(direction);
            XYZ planarDirection = new(direction.X, direction.Y, 0);
            perimeterPlacements.Add(new PlacementCandidate(
                planarDirection,
                contourLine.Geometry.Length,
                contourLine.BoundElementIds,
                index));
            requests.Add(new DimensionPlacementRequest(
                contourLine.Geometry,
                contourLine.DimensionElementIds,
                dimensionType,
                new TextLayoutChainAxes(direction, contourLine.OutwardNormal),
                UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm),
                WithPerimeterOverhang(contourLine.Geometry)));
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
            roomPlacements.Add(new PlacementCandidate(
                planarDirection,
                roomLine.AlongMax - roomLine.AlongMin,
                RoomLineDimensionIdCollector.CollectBoundElementIds(roomLine),
                index));
            requests.Add(new DimensionPlacementRequest(
                dimLine,
                roomLine.DimensionElementIds,
                dimensionType,
                new TextLayoutChainAxes(direction, roomLine.Perpendicular),
                UnitManager.MmToFoot(RoomOffsetLineBuilder.OffsetMm(roomLine)),
                dimLine));
            index++;
        }

        return new Batch(perimeterPlacements, roomPlacements, requests);
    }

    private static DimensionType ForDirection(XYZ direction)
        => IsHorizontal(direction)
            ? PlanDimensionSettings.HorizontalType
            : PlanDimensionSettings.VerticalType;

    private static bool IsHorizontal(XYZ direction)
    {
        double absX = Math.Abs(direction.X);
        double absY = Math.Abs(direction.Y);
        return absX >= absY;
    }

    private static void SortByBoundDensity(List<PlacementCandidate> placements)
    {
        placements.Sort(static (first, second) =>
        {
            double secondDensity = Density(second);
            double firstDensity = Density(first);
            int compared = secondDensity.CompareTo(firstDensity);
            return compared != 0 ? compared : first.RequestIndex.CompareTo(second.RequestIndex);
        });

        static double Density(PlacementCandidate placement)
        {
            if (placement.Length <= 0)
            {
                return 0;
            }

            double density = placement.BoundElementIds.Count / placement.Length;
            return density;
        }
    }

    // Продольные пределы финальные: локальный merge (02), дотяг до стен (03), общий merge (06).
    private static Line? TryBuildDimensionLine(RoomLine line)
    {
        double span = line.AlongMax - line.AlongMin;
        return span < 1e-9
            ? null
            : CanonicalLineBuilder.Build(
            line.Direction,
            line.Perpendicular,
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset,
            PlanDimensionSettings.CutZ);
    }

    private static Line WithPerimeterOverhang(Line line)
    {
        if (!line.IsBound)
        {
            return line;
        }

        double overhangFt = UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        XYZ startPoint = line.GetEndPoint(0);
        XYZ endPoint = line.GetEndPoint(1);
        (XYZ start, XYZ end) = DimensionLineOverhang.Extend(startPoint, endPoint, overhangFt);
        XYZ overhangStart = new(start.X, start.Y, startPoint.Z);
        XYZ overhangEnd = new(end.X, end.Y, endPoint.Z);
        return Line.CreateBound(overhangStart, overhangEnd);
    }
}
