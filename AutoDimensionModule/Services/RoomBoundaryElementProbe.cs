using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Шаг 2.5: axis-aligned квадрат BoundaryIdPlanProbeSizeMm в мировых XY на секущей Cut Plane,
// центр = середина IFC-кривой.
// Кандидаты стен/колонн активного вида и их плановая геометрия кэшируются один раз на прогон.
// Пересечение — нативный Outline.Intersects на общем слое cut ± 5 фут. Стена ещё параллельна либо перпендикулярна
// IFC-сегменту.
internal static class RoomBoundaryElementProbe
{
    private static readonly double _halfSizeFt =
        UnitManager.MmToFoot(DimensionThresholds.BoundaryIdPlanProbeSizeMm) * 0.5;

    private const double BoxEpsilonFt = 1e-6;

    internal sealed class Probe(PlanHostSnapshot snapshot)
    {
        private readonly double _cutElevation = snapshot.CutElevation;
        private readonly IReadOnlyList<PlanHostSnapshot.Host> _hosts = snapshot.Hosts;

        public ElementId Resolve(XYZ midpoint, IList<XYZ> points)
        {
            if (!TryCreateSquare(midpoint, points, out RoomBoundaryPlanProbe.ProbeSquare square))
            {
                return ElementId.InvalidElementId;
            }

            Outline probeBox = PlanOutline.FromXy(
                midpoint.X - _halfSizeFt,
                midpoint.Y - _halfSizeFt,
                midpoint.X + _halfSizeFt,
                midpoint.Y + _halfSizeFt,
                _cutElevation);

            ElementId best = ElementId.InvalidElementId;
            double bestDistance = double.PositiveInfinity;

            foreach (PlanHostSnapshot.Host host in _hosts)
            {
                if (!host.Section.Intersects(probeBox, 0))
                {
                    continue;
                }

                double distance = host.IsWall
                    ? WallDistance(square, host.WallAxes)
                    : DistanceXy(midpoint, host.LocationCurve, host.LocationPoint, host.ViewBox);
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
    }

    private static bool TryCreateSquare(XYZ midpoint, IList<XYZ> points, out RoomBoundaryPlanProbe.ProbeSquare square)
    {
        square = new RoomBoundaryPlanProbe.ProbeSquare(XYZ.Zero, XYZ.BasisX);
        int middle = (points.Count - 1) / 2;
        if (points.Count < 2
            || points[0].IsAlmostEqualTo(points[^1])
            || points[middle].IsAlmostEqualTo(points[middle + 1]))
        {
            return false;
        }

        XYZ delta = points[middle + 1] - points[middle];
        XYZ direction = new(delta.X, delta.Y, 0);
        if (direction.GetLength() <= 1e-9)
        {
            return false;
        }

        square = new RoomBoundaryPlanProbe.ProbeSquare(midpoint, direction);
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

        XYZ boxCenter = (box.Min + box.Max) * 0.5;
        XYZ target = point ?? boxCenter;
        double dx = target.X - probe.X;
        double dy = target.Y - probe.Y;
        return Hypot(dx, dy);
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
        double dx = point.X - probe.X;
        double dy = point.Y - probe.Y;
        return Hypot(dx, dy);
    }

    private static bool IsLowerId(ElementId candidate, ElementId current) =>
        current == ElementId.InvalidElementId || ElementIdHelper.GetRaw(candidate) < ElementIdHelper.GetRaw(current);

    private static double Hypot(double dx, double dy)
    {
        double sumOfSquares = (dx * dx) + (dy * dy);
        return Math.Sqrt(sumOfSquares);
    }
}