using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Угол — пробник в вершине, не чужой BoundaryElementId.
internal static class DimensionLineIds
{
    // Стык угла: концы ближе CornerJoinMm.
    private static double EndpointJoin => UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);

    internal readonly record struct BoundSegment(XYZ Start, XYZ End);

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

    internal static bool IsCornerAt(BoundSegment own, BoundSegment neighbor, XYZ point, bool perpendicularOnly = true)
    {
        XYZ ownDelta = own.End - own.Start;
        XYZ neighborDelta = neighbor.End - neighbor.Start;
        if (ownDelta.IsZeroLength() || neighborDelta.IsZeroLength())
        {
            return false;
        }

        XYZ ownDirection = ownDelta.Normalize();
        XYZ neighborDirection = neighborDelta.Normalize();
        bool angleMatches = perpendicularOnly
            ? SegmentMergePredicate.ArePerpendicular(ownDirection, neighborDirection)
            : !SegmentMergePredicate.AreParallel(ownDirection, neighborDirection);
        return angleMatches && PointOnSegment(point, neighbor);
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
