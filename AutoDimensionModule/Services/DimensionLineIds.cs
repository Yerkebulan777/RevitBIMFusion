using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// Outline комнат остаётся в DimensionElementIds. Reference обеих сторон — уникальные BoundaryElementId.
// Угол помещения — пробник 150×150 в RoomLineDimensionIdCollector, не чужой BoundaryElementId.
// Угол контура — тот же квадрат в PerimeterContour, все кандидаты, не только ближайший.
// Outline — PlanHostSnapshot.CollectOutlineIds.
internal static class DimensionLineIds
{
    // IFC-петля не схлопывает концы в одну точку: зазор ≤ 0,5 мм она уже считает соединённым.
    private const double EndpointJoin = DimensionThresholds.CornerJoinMm / 304.8;

    internal readonly record struct BoundSegment(XYZ Start, XYZ End, long Id);

    internal sealed class NeighborEndIndex
    {
        private readonly PlanXyIndex _index;

        public NeighborEndIndex(IReadOnlyList<BoundSegment> neighbors)
        {
            _index = new PlanXyIndex(1);
            for (int i = 0; i < neighbors.Count; i++)
            {
                BoundSegment neighbor = neighbors[i];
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

        internal void CollectNear(XYZ point, Action<int> visitor) =>
            _index.Visit(XyBox.Around(point.X, point.Y, EndpointJoin), visitor);
    }

    // BoundId ∪ outline-port. Id угла сюда не копируется: его ставит пробник на стыке.
    internal static IReadOnlyList<long> CollectRoom(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<BoundSegment> ownSegments,
        double pad,
        Func<RoomLineCornerJoin.AxisSpan, double, IReadOnlyList<long>>? outlineIds = null)
    {
        var ids = new SortedSet<long>(ownSegments.Select(static own => own.Id).Where(static id => id != 0));
        if (outlineIds is not null)
        {
            ids.UnionWith(outlineIds(line, pad));
        }

        return [.. ids];
    }

    internal static bool IsCornerAt(BoundSegment own, BoundSegment neighbor, XYZ point)
    {
        XYZ ownDelta = own.End - own.Start;
        XYZ neighborDelta = neighbor.End - neighbor.Start;
        if (ownDelta.IsZeroLength() || neighborDelta.IsZeroLength())
        {
            return false;
        }

        double alignment = Math.Abs(ownDelta.Normalize().DotProduct(neighborDelta.Normalize()));
        return alignment < SegmentMergePredicate.AlmostEqualTolerance
            && PointOnSegment(point, neighbor);
    }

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
