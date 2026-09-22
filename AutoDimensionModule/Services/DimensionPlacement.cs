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
    Line DimensionLine,
    int TraceId);

// TX, Policy.Apply, Session seed, debug — у координатора. Create только TryCreate; snapshot/solve/Apply — сессия.
internal static class DimensionPlacement
{
    private sealed record PlacementCandidate(XYZ Direction, double Length, IReadOnlyList<long> BoundElementIds, int RequestIndex);

    private sealed record Batch(IReadOnlyList<PlacementCandidate> Perimeter, IReadOnlyList<PlacementCandidate> Rooms, IReadOnlyList<DimensionPlacementRequest> Requests);

    internal static List<ElementId> CreateDimensionsInOrder(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines)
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
        var created = new List<ElementId>();
        foreach (PlacementCandidate placement in perimeter.Concat(horizontal).Concat(vertical))
        {
            DimensionPlacementRequest request = batch.Requests[placement.RequestIndex];
            if (PlanLineDimensioner.TryCreate(view, request, cache) is Dimension dimension)
            {
                layout.Remember(dimension, request.Layout);
                AutoDimChainMark.Tag(dimension);
                created.Add(dimension.Id);
                DimLineJournal.NoteDimension(request.TraceId, ElementIdHelper.GetRaw(dimension.Id));
            }
        }

        return created;
    }

    private static Batch Build(IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        var roomPlacements = new List<PlacementCandidate>(roomLines.Count);
        var perimeterPlacements = new List<PlacementCandidate>(perimeterLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        int index = 0;
        foreach (DimLine contourLine in perimeterLines)
        {
            Line geometry = contourLine.RequireGeometry();
            XYZ direction = geometry.Direction;
            DimensionType dimensionType = ForDirection(direction);
            perimeterPlacements.Add(new PlacementCandidate(
                new XYZ(direction.X, direction.Y, 0),
                geometry.Length,
                contourLine.DimensionElementIds,
                index));
            requests.Add(new DimensionPlacementRequest(
                geometry,
                contourLine.DimensionElementIds,
                dimensionType,
                new TextLayoutChainAxes(direction, contourLine.OutwardNormal),
                WithOverhang(geometry),
                contourLine.TraceId));
            index++;
        }

        foreach (DimLine roomLine in roomLines)
        {
            if (roomLine.TryToLine(PlanDimensionSettings.CutZ) is not Line dimLine)
            {
                continue;
            }

            XYZ direction = dimLine.Direction;
            DimensionType dimensionType = ForDirection(direction);
            roomPlacements.Add(new PlacementCandidate(
                new XYZ(direction.X, direction.Y, 0),
                roomLine.AlongMax - roomLine.AlongMin,
                RoomLineDimensionIdCollector.CollectBoundElementIds(roomLine),
                index));
            requests.Add(new DimensionPlacementRequest(
                dimLine,
                roomLine.DimensionElementIds,
                dimensionType,
                new TextLayoutChainAxes(direction, roomLine.Perpendicular),
                WithOverhang(dimLine),
                roomLine.TraceId));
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

    private static Line WithOverhang(Line line)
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
