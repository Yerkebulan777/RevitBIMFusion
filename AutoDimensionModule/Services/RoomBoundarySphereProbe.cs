using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Шаг 2.5: шар Ø BoundaryIdSphereDiameterMm. Z = секущая Cut Plane диапазона вида.
// Кэш на прогон: один view-scoped сбор стен/колонн вместо FilteredElementCollector на каждую
// IFC-кривую. На кривую: AABB-префильр в мировой системе модели (get_BoundingBox(view) — бокс
// геометрии, отображённой в этом плане; null → модельный бокс), затем
// id-scoped ElementIntersectsSolidFilter — тот же точный clash-тест, что и раньше.
// Скрытая отделка не попадает. Разделители шаром не ищем.
internal static class RoomBoundarySphereProbe
{
    private static readonly BuiltInCategory[] _hostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    private static readonly double _radiusFt =
        UnitManager.MmToFoot(DimensionThresholds.BoundaryIdSphereDiameterMm) * 0.5;

    private static readonly double _outwardFt = UnitManager.MmToFoot(DimensionThresholds.BoundaryIdSphereOutwardMm);

    // Запас граничных сравнений AABB: лишний кандидат безвреден (точная фаза отсечёт),
    // потерянный менял бы привязку.
    private const double BoxEpsilonFt = 1e-6;

    // Кандидат прогона: ElementId, бокс в мировой системе модели, ось/точка — для тай-брейка по XY.
    private sealed record Candidate(ElementId Id, BoundingBoxXYZ ModelBox, Curve? LocationCurve, XYZ? LocationPoint);

    internal sealed class Probe
    {
        private readonly Document _doc;
        private readonly Solid? _template;
        private readonly double _cutPlaneZ;
        private readonly List<Candidate> _candidates;

        public Probe(ViewPlan view)
        {
            _doc = view.Document;
            _template = TryCreateSphere();
            _cutPlaneZ = CutPlaneElevation(view);
            _candidates = CollectCandidates(view);
        }

        public ElementId Resolve(Room room, XYZ midpoint, IList<XYZ> points)
        {
            if (_template is null || !TryCenter(room, midpoint, points, _cutPlaneZ, out XYZ center))
            {
                return ElementId.InvalidElementId;
            }

            var near = new List<Candidate>();

            foreach (Candidate candidate in _candidates)
            {
                if (OverlapsBox(candidate.ModelBox, center))
                {
                    near.Add(candidate);
                }
            }

            if (near.Count == 0)
            {
                return ElementId.InvalidElementId;
            }

            ICollection<ElementId> hits;
            try
            {
                var nearIds = new List<ElementId>(near.Count);
                foreach (Candidate candidate in near)
                {
                    nearIds.Add(candidate.Id);
                }

                Solid sphere = SolidUtils.CreateTransformed(_template, Transform.CreateTranslation(center));
                hits = new FilteredElementCollector(_doc, nearIds)
                    .WherePasses(new ElementIntersectsSolidFilter(sphere))
                    .ToElementIds();
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                return ElementId.InvalidElementId;
            }

            return NearestByXy(near, hits, center);
        }

        // Пересечение бокса с AABB сферы по каждой оси — именно overlap, не containment:
        // верх сферы выходит над плоскостью среза, containment отсекал бы любого кандидата.
        private static bool OverlapsBox(BoundingBoxXYZ box, XYZ center)
        {
            XYZ min = box.Min;
            XYZ max = box.Max;
            return center.X - _radiusFt <= max.X + BoxEpsilonFt && min.X - BoxEpsilonFt <= center.X + _radiusFt
                && center.Y - _radiusFt <= max.Y + BoxEpsilonFt && min.Y - BoxEpsilonFt <= center.Y + _radiusFt
                && center.Z - _radiusFt <= max.Z + BoxEpsilonFt && min.Z - BoxEpsilonFt <= center.Z + _radiusFt;
        }

        private static List<Candidate> CollectCandidates(ViewPlan view)
        {
            var candidates = new List<Candidate>();

            foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                         .WherePasses(new ElementMulticategoryFilter(_hostCategories))
                         .WhereElementIsNotElementType())
            {
                // Бокс геометрии, отображённой в виде; не отображается (null) — модельный бокс
                // в мировой системе. Оба пустые — элемент вне поиска, как и для прежнего
                // BoundingBoxIntersectsFilter (бокса у него нет — тест не проходит).
                BoundingBoxXYZ? modelBox = element.get_BoundingBox(view) ?? element.get_BoundingBox(null);
                if (modelBox is null)
                {
                    continue;
                }

                candidates.Add(new Candidate(
                    element.Id,
                    modelBox,
                    (element.Location as LocationCurve)?.Curve,
                    (element.Location as LocationPoint)?.Point));
            }

            return candidates;
        }

        // Победитель — минимальная XY-дистанция до оси/точки из кэша; при равенстве — первый
        // по порядку кэша (стабильный тай-брейк, не зависящий от порядка Revit-коллектора).
        private static ElementId NearestByXy(List<Candidate> near, ICollection<ElementId> hits, XYZ center)
        {
            var hitSet = new HashSet<ElementId>(hits);
            ElementId best = ElementId.InvalidElementId;
            double bestDistance = double.PositiveInfinity;

            foreach (Candidate candidate in near)
            {
                if (!hitSet.Contains(candidate.Id))
                {
                    continue;
                }

                double distance = DistanceXy(center, candidate.LocationCurve, candidate.LocationPoint);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = candidate.Id;
                }
            }

            return best;
        }
    }

    private static Solid? TryCreateSphere()
    {
        try
        {
            Arc arc = Arc.Create(new XYZ(0, 0, -_radiusFt), new XYZ(0, 0, _radiusFt), new XYZ(_radiusFt, 0, 0));
            Line axis = Line.CreateBound(new XYZ(0, 0, _radiusFt), new XYZ(0, 0, -_radiusFt));
            CurveLoop loop = new();
            loop.Append(arc);
            loop.Append(axis);
            var frame = new Frame(XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ);
            return GeometryCreationUtilities.CreateRevolvedGeometry(frame, [loop], 0, 2.0 * Math.PI);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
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

    private static bool TryCenter(Room room, XYZ midpoint, IList<XYZ> points, double cutPlaneZ, out XYZ center)
    {
        center = XYZ.Zero;
        int middle = (points.Count - 1) / 2;
        if (points.Count < 2
            || points[0].IsAlmostEqualTo(points[^1])
            || points[middle].IsAlmostEqualTo(points[middle + 1]))
        {
            return false;
        }

        if (!GeometryHelper.TryResolveOutwardNormalByWinding(
                Line.CreateBound(points[middle], points[middle + 1]),
                room,
                DimensionThresholds.RoomPolygonProbeMm,
                out XYZ outward))
        {
            return false;
        }

        (double x, double y, double z) = RoomBoundarySpherePose.Center(
            midpoint.X, midpoint.Y, outward.X, outward.Y, cutPlaneZ, _outwardFt);
        center = new XYZ(x, y, z);
        return true;
    }

    private static double DistanceXy(XYZ probe, Curve? curve, XYZ? point)
    {
        if (curve is not null)
        {
            return DistanceToCurveXy(probe, curve);
        }

        return point is not null ? Hypot(point.X - probe.X, point.Y - probe.Y) : double.PositiveInfinity;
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

    private static double Hypot(double dx, double dy) => Math.Sqrt((dx * dx) + (dy * dy));
}
