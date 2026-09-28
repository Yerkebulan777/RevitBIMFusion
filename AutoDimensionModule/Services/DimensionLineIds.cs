using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Один контракт Id размерной линии: Bound ∪ end-joins ∪ outline (комнаты), только outline (периметр).
// Outline — PlanHostSnapshot.CollectOutlineIds.
internal static class DimensionLineIds
{
    // IFC-петля не схлопывает концы в одну точку: зазор ≤ 0,5 мм она уже считает соединённым.
    private const double EndpointJoin = DimensionThresholds.CornerJoinMm / 304.8;

    internal readonly record struct BoundSegment(XYZ Start, XYZ End, long Id);

    internal sealed class NeighborEndIndex
    {
        private readonly IReadOnlyList<BoundSegment> _neighbors;
        private readonly PlanXyIndex _index;

        public NeighborEndIndex(IReadOnlyList<BoundSegment> neighbors)
        {
            _neighbors = neighbors;
            _index = new PlanXyIndex(1);
            for (int i = 0; i < neighbors.Count; i++)
            {
                BoundSegment neighbor = neighbors[i];
                if (neighbor.Id == 0)
                {
                    continue;
                }

                _index.Add(
                    i,
                    XyBox.FromCorners(
                        neighbor.Start.X,
                        neighbor.Start.Y,
                        neighbor.End.X,
                        neighbor.End.Y,
                        EndpointJoin));
            }
        }

        internal void CollectNear(XYZ point, Action<BoundSegment> visitor) =>
            _index.Visit(
                XyBox.Around(point.X, point.Y, EndpointJoin),
                index => visitor(_neighbors[index]));
    }

    // Стадия 07: BoundId ∪ перпендикулярные finish-стыки ∪ outline-port.
    internal static IReadOnlyList<long> CollectRoom(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<BoundSegment> ownSegments,
        NeighborEndIndex neighbors,
        double pad,
        Func<RoomLineCornerJoin.AxisSpan, double, IReadOnlyList<long>>? outlineIds = null)
    {
        var ids = new SortedSet<long>(ownSegments.Select(static own => own.Id).Where(static id => id != 0));
        AddPerpendicularEndIds(ownSegments, neighbors, ids);
        if (outlineIds is not null)
        {
            ids.UnionWith(outlineIds(line, pad));
        }

        return [.. ids];
    }

    // Стык исходных finish (до offset): ось поперечной стены после inward-сдвига часто лежит
    // за AlongMin/AlongMax и не проходит Outline — BoundId угла всё равно нужен для размера.
    private static void AddPerpendicularEndIds(
        IReadOnlyList<BoundSegment> ownSegments,
        NeighborEndIndex neighbors,
        SortedSet<long> ids)
    {
        foreach (BoundSegment own in ownSegments)
        {
            neighbors.CollectNear(own.Start, neighbor => TryAddEnd(own, neighbor, ids));
            neighbors.CollectNear(own.End, neighbor => TryAddEnd(own, neighbor, ids));
        }
    }

    private static void TryAddEnd(BoundSegment own, BoundSegment neighbor, SortedSet<long> ids)
    {
        if (neighbor.Id != 0 && IsPerpendicularNeighbor(own, neighbor))
        {
            _ = ids.Add(neighbor.Id);
        }
    }

    internal static bool IsPerpendicularNeighbor(BoundSegment own, BoundSegment neighbor)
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
}
