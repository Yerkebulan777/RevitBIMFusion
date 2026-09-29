using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Axis-aligned квадрат BoundaryIdPlanProbeSizeMm в мировых XY на секущей Cut Plane.
// Хорда: центр = середина части (FinishProbeStepMm), остаётся ближайший хост.
// Угол контура: центр в вершине, Intersecting отдаёт всех кандидатов квадрата.
// Кандидаты стен/колонн активного вида — XY-сетка snapshot, затем тот же Outline.Intersects / дистанция.
// Пересечение — нативный Outline.Intersects на общем слое cut ± 5 фут. Стена ещё параллельна либо перпендикулярна
// IFC-сегменту.
internal static class RoomBoundaryElementProbe
{
    private static double HalfSizeFt =>
        UnitManager.MmToFoot(DimensionThresholds.BoundaryIdPlanProbeSizeMm) * 0.5;

    private const double BoxEpsilonFt = 1e-6;

    internal sealed class Probe(PlanHostSnapshot snapshot)
    {
        private readonly double _cutElevation = snapshot.CutElevation;

        // Те же части, что у хорды отделки. Периметр забирает уникальные Id без сегментов.
        internal List<(XYZ Start, XYZ End, ElementId Id)> Pieces(XYZ start, XYZ end)
        {
            double lengthFt = start.DistanceTo(end);
            int count = DimensionThresholds.FinishProbePieceCount(
                UnitManager.FootToMm(lengthFt),
                DimensionThresholds.FinishProbeStepMm);
            var pieces = new List<(XYZ Start, XYZ End, ElementId Id)>(count);
            XYZ delta = end - start;
            for (int index = 0; index < count; index++)
            {
                XYZ pieceStart = start + (delta * (index / (double)count));
                XYZ pieceEnd = start + (delta * ((index + 1) / (double)count));
                XYZ midpoint = (pieceStart + pieceEnd) * 0.5;
                pieces.Add((pieceStart, pieceEnd, Resolve(midpoint, [pieceStart, pieceEnd])));
            }

            return pieces;
        }

        public ElementId Resolve(XYZ midpoint, IList<XYZ> points)
        {
            ElementId best = ElementId.InvalidElementId;
            double bestDistance = double.PositiveInfinity;
            Visit(midpoint, points, (id, distance) =>
            {
                if (distance < bestDistance - BoxEpsilonFt
                    || (Math.Abs(distance - bestDistance) <= BoxEpsilonFt && IsLowerId(id, best)))
                {
                    bestDistance = distance;
                    best = id;
                }
            });
            return best;
        }

        // Все кандидаты того же квадрата: ближайший один хост теряет поперечную стену угла.
        internal List<ElementId> Intersecting(XYZ midpoint, IList<XYZ> points)
        {
            var ids = new List<ElementId>();
            Visit(midpoint, points, (id, _) => ids.Add(id));
            return ids;
        }

        private void Visit(XYZ midpoint, IList<XYZ> points, Action<ElementId, double> accept)
        {
            if (!TryCreateSquare(midpoint, points, out RoomBoundaryPlanProbe.ProbeSquare square))
            {
                return;
            }

            Outline probeBox = PlanOutline.FromXy(
                midpoint.X - HalfSizeFt,
                midpoint.Y - HalfSizeFt,
                midpoint.X + HalfSizeFt,
                midpoint.Y + HalfSizeFt,
                _cutElevation);

            snapshot.VisitIntersecting(probeBox, host =>
            {
                if (!host.Section.Intersects(probeBox, 0))
                {
                    return true;
                }

                double distance = host.IsWall
                    ? WallDistance(square, host.WallAxes)
                    : DistanceXy(midpoint, host.LocationCurve, host.LocationPoint, host.ViewBox);
                if (!double.IsPositiveInfinity(distance))
                {
                    accept(host.Id, distance);
                }

                return true;
            });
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
        => axes.Select(axis => RoomBoundaryPlanProbe.TryWallDistance(square, axis, out double distance) ? distance : double.PositiveInfinity)
            .DefaultIfEmpty(double.PositiveInfinity)
            .Min();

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
        current == ElementId.InvalidElementId || ElementIdHelper.GetRaw(candidate) < ElementIdHelper.GetRaw(current);

    private static double Hypot(double dx, double dy) => Math.Sqrt((dx * dx) + (dy * dy));
}