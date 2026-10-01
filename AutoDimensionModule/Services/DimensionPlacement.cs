using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Along — ось размерной линии. ShiftNormal — та же нормаль сдвига, что у DimLine.
internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    IReadOnlyList<long> Ids,
    DimensionType Type,
    TextLayoutChainAxes Layout,
    Line DimensionLine,
    DimLine Source);

// TX, Policy.Apply, Session seed, debug — у координатора. Create только TryCreateDimension; snapshot/solve/Apply — сессия.
internal static class DimensionPlacement
{
    private sealed record PlacementCandidate(XYZ Direction, double Length, int RequestIndex)
    {
        public List<Reference> References { get; init; } = [];

        public double Density { get; init; }
    }

    private sealed record Batch(IReadOnlyList<PlacementCandidate> Perimeter, IReadOnlyList<PlacementCandidate> Rooms, IReadOnlyList<DimensionPlacementRequest> Requests);

    internal static List<ElementId> CreateDimensionsInOrder(
        View view,
        DimensionTextLayoutSession layout,
        IReadOnlyList<DimLine> perimeterLines,
        IReadOnlyList<DimLine> roomLines,
        PlanLineDimensioner.GeometryCache cache)
    {
        Batch batch = Build(perimeterLines, roomLines);
        List<PlacementCandidate> perimeter = WithReferences(view, cache, batch, batch.Perimeter);
        var horizontal = new List<PlacementCandidate>();
        var vertical = new List<PlacementCandidate>();
        foreach (PlacementCandidate room in WithReferences(view, cache, batch, batch.Rooms))
        {
            (IsHorizontal(room.Direction) ? horizontal : vertical).Add(room);
        }

        perimeter.Sort(Denser);
        horizontal.Sort(Denser);
        vertical.Sort(Denser);

        var created = new List<ElementId>();
        foreach (PlacementCandidate placement in perimeter.Concat(horizontal).Concat(vertical))
        {
            DimensionPlacementRequest request = batch.Requests[placement.RequestIndex];
            if (PlanLineDimensioner.TryCreateDimension(view, request.DimensionLine, placement.References, request.Type) is Dimension dimension)
            {
                layout.Remember(dimension, request.Layout);
                created.Add(dimension.Id);
                DimLineJournal.NoteDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id));
            }
        }

        return created;
    }

    private static Batch Build(IReadOnlyList<DimLine> perimeterLines, IReadOnlyList<DimLine> roomLines)
    {
        var roomPlacements = new List<PlacementCandidate>(roomLines.Count);
        var perimeterPlacements = new List<PlacementCandidate>(perimeterLines.Count);
        var requests = new List<DimensionPlacementRequest>(perimeterLines.Count + roomLines.Count);

        foreach (DimLine contourLine in perimeterLines)
        {
            Line geometry = contourLine.RequireGeometry();
            Append(perimeterPlacements, requests, contourLine, geometry, geometry.Length);
        }

        foreach (DimLine roomLine in roomLines)
        {
            if (roomLine.TryToLine(PlanDimensionSettings.CutZ) is not Line dimLine)
            {
                continue;
            }

            Append(roomPlacements, requests, roomLine, dimLine, roomLine.Length);
        }

        return new Batch(perimeterPlacements, roomPlacements, requests);
    }

    // Reference размера — уникальный список BoundaryElementId; порядок размещения — по плотности реальных references.
    private static void Append(
        List<PlacementCandidate> placements,
        List<DimensionPlacementRequest> requests,
        DimLine line,
        Line geometry,
        double length)
    {
        IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
        XYZ direction = geometry.Direction;
        placements.Add(new PlacementCandidate(
            new XYZ(direction.X, direction.Y, 0),
            length,
            requests.Count));
        requests.Add(new DimensionPlacementRequest(
            geometry,
            bound,
            ForDirection(direction),
            new TextLayoutChainAxes(direction, line.ShiftNormal),
            WithOverhang(geometry),
            line));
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

    // References каждой линии считаются один раз: по ним порядок размещения и сам размер.
    private static List<PlacementCandidate> WithReferences(
        View view,
        PlanLineDimensioner.GeometryCache cache,
        Batch batch,
        IReadOnlyList<PlacementCandidate> candidates)
        => [.. candidates.Select(candidate =>
        {
            DimensionPlacementRequest request = batch.Requests[candidate.RequestIndex];
            List<Reference> references = PlanLineDimensioner.CollectReferences(view, request.Line, request.Ids, cache);
            return candidate with
            {
                References = references,
                Density = DimensionReferenceDensity.PerMetre(references.Count, UnitManager.FootToWholeMm(candidate.Length)),
            };
        })];

    // Плотнее references на погонный метр — раньше; при равной — порядок линий в Batch.
    private static int Denser(PlacementCandidate first, PlacementCandidate second)
    {
        int compared = second.Density.CompareTo(first.Density);
        return compared != 0 ? compared : first.RequestIndex.CompareTo(second.RequestIndex);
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
