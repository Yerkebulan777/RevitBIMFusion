using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryElementProbe
{
    private const double BoxEpsilonFt = 1e-6;

    internal sealed class Probe(PlanHostSnapshot snapshot, double squareMm)
    {
        private readonly double _cutElevation = snapshot.CutElevation;
        private readonly double _halfSizeFt = UnitManager.MmToFoot(squareMm) * 0.5;

        internal List<(XYZ Start, XYZ End, ElementId Id)> SplitIntoProbedPieces(XYZ start, XYZ end)
        {
            double lengthFt = start.DistanceTo(end);
            int count = DimensionThresholds.CalculateProbePieceCount(
                UnitManager.FootToMm(lengthFt),
                DimensionThresholds.AlongProbeStepMm);
            var pieces = new List<(XYZ Start, XYZ End, ElementId Id)>(count);
            XYZ delta = end - start;
            for (int index = 0; index < count; index++)
            {
                XYZ pieceStart = start + (delta * (index / (double)count));
                XYZ pieceEnd = start + (delta * ((index + 1) / (double)count));
                XYZ midpoint = (pieceStart + pieceEnd) * 0.5;
                pieces.Add((pieceStart, pieceEnd, FindNearestElement(midpoint, [pieceStart, pieceEnd])));
            }

            return pieces;
        }

        public ElementId FindNearestElement(XYZ midpoint, IList<XYZ> points)
        {
            ElementId best = ElementId.InvalidElementId;
            double bestDistance = double.PositiveInfinity;
            VisitNearbyElements(midpoint, points, (id, distance) =>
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

        internal List<ElementId> FindIntersectingElements(XYZ midpoint, IList<XYZ> points)
        {
            var ids = new List<ElementId>();
            VisitNearbyElements(midpoint, points, (id, _) => ids.Add(id));
            return ids;
        }

        private void VisitNearbyElements(XYZ midpoint, IList<XYZ> points, Action<ElementId, double> accept)
        {
            if (!TryCreateSquare(midpoint, points, out RoomBoundaryWallProbe.ProbeSquare square))
            {
                return;
            }

            Outline probeBox = PlanOutline.CreateFromBounds(
                midpoint.X - _halfSizeFt,
                midpoint.Y - _halfSizeFt,
                midpoint.X + _halfSizeFt,
                midpoint.Y + _halfSizeFt,
                _cutElevation);

            snapshot.VisitIntersecting(probeBox, host =>
            {
                double distance = host.IsWall
                    ? RoomBoundaryWallProbe.SeenWallDistanceFt(square, probeBox, host.Section, host.WallAxes)
                    : ColumnDistanceFt(midpoint, probeBox, host);
                if (!double.IsPositiveInfinity(distance))
                {
                    accept(host.Id, distance);
                }

                return true;
            });
        }

        private static double ColumnDistanceFt(XYZ midpoint, Outline probeBox, PlanHostSnapshot.Host host)
        {
            if (!host.Section.Intersects(probeBox, 0))
            {
                return double.PositiveInfinity;
            }

            return CalculateDistanceXy(midpoint, host.LocationCurve, host.LocationPoint, host.ViewBox);
        }
    }

    private static bool TryCreateSquare(XYZ midpoint, IList<XYZ> points, out RoomBoundaryWallProbe.ProbeSquare square)
    {
        square = new RoomBoundaryWallProbe.ProbeSquare(XYZ.Zero, XYZ.BasisX);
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

        square = new RoomBoundaryWallProbe.ProbeSquare(midpoint, direction);
        return true;
    }

    private static double CalculateDistanceXy(XYZ probe, Curve? curve, XYZ? point, BoundingBoxXYZ box)
    {
        if (curve is not null)
        {
            return CalculateDistanceToCurveXy(probe, curve);
        }

        XYZ target = point ?? ((box.Min + box.Max) * 0.5);
        return PlanarMath.DistanceXy(target, probe);
    }

    private static double CalculateDistanceToCurveXy(XYZ probe, Curve curve)
    {
        XYZ onCurve = new(probe.X, probe.Y, curve.GetEndPoint(0).Z);
        IntersectionResult? projection = curve.Project(onCurve);
        if (projection is null)
        {
            return double.PositiveInfinity;
        }

        return PlanarMath.DistanceXy(projection.XYZPoint, probe);
    }

    private static bool IsLowerId(ElementId candidate, ElementId current) =>
        current == ElementId.InvalidElementId || ElementIdHelper.GetRaw(candidate) < ElementIdHelper.GetRaw(current);
}