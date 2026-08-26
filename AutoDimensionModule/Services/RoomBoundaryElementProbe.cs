using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Шаг 2.5: axis-aligned квадрат BoundaryIdPlanProbeSizeMm в мировых XY на секущей Cut Plane,
// центр = середина IFC-кривой.
// Кандидаты стен/колонн активного вида и их плановая геометрия кэшируются один раз на прогон.
// Стена должна пересечь квадрат конечной осевой полосой и быть параллельной либо перпендикулярной
// IFC-сегменту. Колонна проверяется по Outline сечения на Cut Plane.
internal static class RoomBoundaryElementProbe
{
    private static readonly double _halfSizeFt =
        UnitManager.MmToFoot(DimensionThresholds.BoundaryIdPlanProbeSizeMm) * 0.5;

    private const double BoxEpsilonFt = 1e-6;

    internal sealed class Probe
    {
        private readonly double _cutPlaneZ;
        private readonly IReadOnlyList<PlanHostSnapshot.Host> _hosts;

        public Probe(PlanHostSnapshot snapshot, ViewPlan view)
        {
            _cutPlaneZ = CutPlaneElevation(view);
            _hosts = snapshot.Hosts;
        }

        public ElementId Resolve(XYZ midpoint, IList<XYZ> points)
        {
            if (!TryCreateSquare(midpoint, points, out RoomBoundaryPlanProbe.ProbeSquare square))
            {
                return ElementId.InvalidElementId;
            }

            ElementId best = ElementId.InvalidElementId;
            double bestDistance = double.PositiveInfinity;

            foreach (PlanHostSnapshot.Host host in _hosts)
            {
                if (!OverlapsBox(host.ModelBox, midpoint))
                {
                    continue;
                }

                double distance = host.IsWall
                    ? WallDistance(square, host.WallAxes)
                    : DistanceXy(midpoint, host.LocationCurve, host.LocationPoint, host.ModelBox);
                if (double.IsPositiveInfinity(distance))
                {
                    continue;
                }

                if (distance < bestDistance - BoxEpsilonFt
                    || (Math.Abs(distance - bestDistance) <= BoxEpsilonFt && IsLowerId(host.Id, best)))
                {
                    bestDistance = distance;
                    best = host.Id;
                }
            }

            return best;
        }

        private bool OverlapsBox(BoundingBoxXYZ box, XYZ center)
        {
            XYZ min = box.Min;
            XYZ max = box.Max;
            return center.X - _halfSizeFt <= max.X + BoxEpsilonFt && min.X - BoxEpsilonFt <= center.X + _halfSizeFt
                && center.Y - _halfSizeFt <= max.Y + BoxEpsilonFt && min.Y - BoxEpsilonFt <= center.Y + _halfSizeFt
                && min.Z - BoxEpsilonFt <= _cutPlaneZ && _cutPlaneZ <= max.Z + BoxEpsilonFt;
        }
    }

    private static double CutPlaneElevation(ViewPlan view)
    {
        PlanViewRange range = view.GetViewRange();
        double offset = range.GetOffset(PlanViewPlane.CutPlane);
        if (view.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level level)
        {
            return level.ProjectElevation + offset;
        }

        return (view.GenLevel?.ProjectElevation ?? view.Origin.Z) + offset;
    }

    private static bool TryCreateSquare(XYZ midpoint, IList<XYZ> points, out RoomBoundaryPlanProbe.ProbeSquare square)
    {
        square = default;
        int middle = (points.Count - 1) / 2;
        if (points.Count < 2
            || points[0].IsAlmostEqualTo(points[^1])
            || points[middle].IsAlmostEqualTo(points[middle + 1]))
        {
            return false;
        }

        TopologyPoint direction = TopologyXyz.ToTopologyPoint(points[middle + 1] - points[middle]);
        if (direction.Length <= 1e-9)
        {
            return false;
        }

        square = new RoomBoundaryPlanProbe.ProbeSquare(
            TopologyXyz.ToTopologyPoint(midpoint),
            direction,
            _halfSizeFt);
        return true;
    }

    private static double WallDistance(RoomBoundaryPlanProbe.ProbeSquare square, IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> axes)
    {
        double best = double.PositiveInfinity;
        foreach (RoomBoundaryPlanProbe.WallAxis axis in axes)
        {
            if (RoomBoundaryPlanProbe.TryWallDistance(square, axis, out double distance) && distance < best)
            {
                best = distance;
            }
        }

        return best;
    }

    private static double DistanceXy(XYZ probe, Curve? curve, XYZ? point, BoundingBoxXYZ box)
    {
        if (curve is not null)
        {
            return DistanceToCurveXy(probe, curve);
        }

        XYZ target = point ?? ((box.Min + box.Max) * 0.5);
        return Hypot(target.X - probe.X, target.Y - probe.Y);
    }

    private static double DistanceToCurveXy(XYZ probe, Curve curve)
    {
        XYZ onCurve = new(probe.X, probe.Y, curve.GetEndPoint(0).Z);
        IntersectionResult? projection = curve.Project(onCurve);
        if (projection is null)
        {
            return double.PositiveInfinity;
        }

        XYZ point = projection.XYZPoint;
        return Hypot(point.X - probe.X, point.Y - probe.Y);
    }

    private static bool IsLowerId(ElementId candidate, ElementId current) =>
        current == ElementId.InvalidElementId || TopologyXyz.GetRawElementId(candidate) < TopologyXyz.GetRawElementId(current);

    private static double Hypot(double dx, double dy) => Math.Sqrt((dx * dx) + (dy * dy));
}