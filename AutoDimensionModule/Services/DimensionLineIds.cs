using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Один контракт Id размерной линии: Bound ∪ along / end-joins ∪ outline.
// Outline — port (prod PlanHostSnapshot.CollectOutlineIds, tes DimensionIdSearchHost).
internal static class DimensionLineIds
{
    // 0.5 мм: IFC-петля считает такой зазор уже соединённым и не схлопывает концы в одну точку.
    private const double EndpointJoin = 0.5 / 304.8;

    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct BoundSegment(XYZ Start, XYZ End, long Id);

    internal readonly record struct SourceAxis(XYZ Start, XYZ Direction, double Length, long Id);

    // Стадия 07: BoundId ∪ перпендикулярные finish-стыки ∪ outline-port.
    internal static IReadOnlyList<long> CollectRoom(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<BoundSegment> ownSegments,
        IReadOnlyList<BoundSegment> neighbors,
        double pad,
        Func<RoomLineCornerJoin.AxisSpan, double, IReadOnlyList<long>>? outlineIds = null)
    {
        var ids = new SortedSet<long>();
        foreach (BoundSegment own in ownSegments)
        {
            if (own.Id != 0)
            {
                _ = ids.Add(own.Id);
            }
        }

        AddPerpendicularEndIds(ownSegments, neighbors, ids);
        MergeOutline(ids, line, pad, outlineIds);
        return [.. ids];
    }

    // Периметр: BoundId ∪ сырые оси вдоль (без Outline — BoundElementIds / вход Placer).
    internal static IReadOnlyList<long> CollectAlong(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<long> boundIds,
        IReadOnlyList<SourceAxis> sources,
        double maxPerpendicularGap)
    {
        var ids = new SortedSet<long>();
        foreach (long boundId in boundIds)
        {
            if (boundId == 0)
            {
                continue;
            }

            _ = ids.Add(boundId);
        }

        XYZ origin = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        double length = line.AlongMax - line.AlongMin;

        foreach (SourceAxis source in sources)
        {
            if (LiesAlong(line.Direction, origin, length, source, maxPerpendicularGap))
            {
                _ = ids.Add(source.Id);
            }
        }

        return [.. ids];
    }

    // Outline-полоса дополняет base (не заменяет along/bound).
    internal static IReadOnlyList<long> WithOutline(
        IReadOnlyList<long> baseIds,
        RoomLineCornerJoin.AxisSpan line,
        double pad,
        Func<RoomLineCornerJoin.AxisSpan, double, IReadOnlyList<long>> outlineIds)
    {
        var ids = new SortedSet<long>(baseIds);
        MergeOutline(ids, line, pad, outlineIds);
        return [.. ids];
    }

    private static void MergeOutline(
        SortedSet<long> ids,
        RoomLineCornerJoin.AxisSpan line,
        double pad,
        Func<RoomLineCornerJoin.AxisSpan, double, IReadOnlyList<long>>? outlineIds)
    {
        if (outlineIds is null)
        {
            return;
        }

        foreach (long id in outlineIds(line, pad))
        {
            _ = ids.Add(id);
        }
    }

    // Стык исходных finish (до offset): ось поперечной стены после inward-сдвига часто лежит
    // за AlongMin/AlongMax и не проходит Outline — BoundId угла всё равно нужен для размера.
    private static void AddPerpendicularEndIds(
        IReadOnlyList<BoundSegment> ownSegments,
        IReadOnlyList<BoundSegment> neighbors,
        SortedSet<long> ids)
    {
        foreach (BoundSegment own in ownSegments)
        {
            foreach (BoundSegment neighbor in neighbors)
            {
                if (neighbor.Id == 0 || !IsPerpendicularNeighbor(own, neighbor))
                {
                    continue;
                }

                _ = ids.Add(neighbor.Id);
            }
        }
    }

    private static bool IsPerpendicularNeighbor(BoundSegment own, BoundSegment neighbor)
    {
        XYZ ownDelta = own.End - own.Start;
        XYZ neighborDelta = neighbor.End - neighbor.Start;
        if (ownDelta.IsZeroLength() || neighborDelta.IsZeroLength())
        {
            return false;
        }

        double alignment = Math.Abs(ownDelta.Normalize().DotProduct(neighborDelta.Normalize()));
        return alignment < SegmentMergePredicate.AlmostEqualTolerance
            && EndTouches(own, neighbor);
    }

    private static bool EndTouches(BoundSegment own, BoundSegment neighbor) =>
        PointOnSegment(own.Start, neighbor) || PointOnSegment(own.End, neighbor);

    private static bool PointOnSegment(XYZ point, BoundSegment segment)
    {
        XYZ delta = segment.End - segment.Start;
        double length = delta.GetLength();
        if (length <= EndpointJoin)
        {
            return false;
        }

        XYZ direction = delta / length;
        XYZ offset = point - segment.Start;
        double along = offset.DotProduct(direction);
        double perpGap = Math.Abs(offset.CrossProduct(direction).Z);
        return perpGap <= EndpointJoin
            && along >= -EndpointJoin
            && along <= length + EndpointJoin;
    }

    // Inclusive [0, length]: кусок на конце фасада тоже Id. Параллельность — |sin| угла осей.
    private static bool LiesAlong(
        XYZ lineDirection,
        XYZ origin,
        double length,
        SourceAxis source,
        double maxPerpendicularGap)
    {
        if (source.Length <= ParallelEpsilon)
        {
            return false;
        }

        double sinZ = Math.Abs(lineDirection.CrossProduct(source.Direction).Z);
        if (sinZ >= SegmentMergePredicate.AlmostEqualTolerance)
        {
            return false;
        }

        XYZ sourceEnd = source.Start + (source.Direction * source.Length);
        XYZ deltaStart = source.Start - origin;
        XYZ deltaEnd = sourceEnd - origin;

        double startGap = Math.Abs(deltaStart.CrossProduct(lineDirection).Z);
        double endGap = Math.Abs(deltaEnd.CrossProduct(lineDirection).Z);
        if (Math.Max(startGap, endGap) > maxPerpendicularGap + ParallelEpsilon)
        {
            return false;
        }

        double alongStart = deltaStart.DotProduct(lineDirection);
        double alongEnd = deltaEnd.DotProduct(lineDirection);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        return alongMax >= -ParallelEpsilon && alongMin <= length + ParallelEpsilon;
    }
}
