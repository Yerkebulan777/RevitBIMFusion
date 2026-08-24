using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Шаг 2.5: шар Ø BoundaryIdSphereDiameterMm. Z = секущая Cut Plane диапазона вида.
// Кэш на прогон: один view-scoped сбор стен/колонн вместо FilteredElementCollector на каждую
// IFC-кривую. На кривую: AABB-префильр в системе координат вида (get_BoundingBox(view) — бокс
// геометрии, отображённой в этом плане; null → модельный бокс в той же системе), затем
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

    // Кандидат прогона: ElementId, бокс в системе вида, ось/точка — для тай-брейка по XY.
    private sealed record Candidate(ElementId Id, BoundingBoxXYZ ViewBox, Curve? LocationCurve, XYZ? LocationPoint);

    internal sealed class Probe
    {
        private readonly Document _doc;
        private readonly Solid? _template;
        private readonly double _cutPlaneZ;
        private readonly Transform _worldToView;
        private readonly List<Candidate> _candidates;

        public Probe(ViewPlan view)
        {
            _doc = view.Document;
            _template = TryCreateSphere();
            _cutPlaneZ = CutPlaneElevation(view);
            _worldToView = CreateWorldToView(view);
            _candidates = CollectCandidates(view, _worldToView);
        }

        public ElementId Resolve(Room room, XYZ midpoint, IList<XYZ> points)
        {
            if (_template is null || !TryCenter(room, midpoint, points, _cutPlaneZ, out XYZ center))
            {
                return ElementId.InvalidElementId;
            }

            var near = new List<Candidate>();
            XYZ viewCenter = _worldToView.OfPoint(center);

            foreach (Candidate candidate in _candidates)
            {
                if (OverlapsBox(candidate.ViewBox, viewCenter))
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
        private static bool OverlapsBox(BoundingBoxXYZ box, XYZ viewCenter)
        {
            XYZ min = box.Min;
            XYZ max = box.Max;
            return viewCenter.X - _radiusFt <= max.X + BoxEpsilonFt && min.X - BoxEpsilonFt <= viewCenter.X + _radiusFt
                && viewCenter.Y - _radiusFt <= max.Y + BoxEpsilonFt && min.Y - BoxEpsilonFt <= viewCenter.Y + _radiusFt
                && viewCenter.Z - _radiusFt <= max.Z + BoxEpsilonFt && min.Z - BoxEpsilonFt <= viewCenter.Z + _radiusFt;
        }

        private static List<Candidate> CollectCandidates(ViewPlan view, Transform worldToView)
        {
            var candidates = new List<Candidate>();

            foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                         .WherePasses(new ElementMulticategoryFilter(_hostCategories))
                         .WhereElementIsNotElementType())
            {
                // Бокс геометрии, отображённой в виде; не отображается (null) — модельный бокс
                // в той же системе координат вида. Оба пустые — элемент вне поиска, как и для
                // прежнего BoundingBoxIntersectsFilter (боксы у него нет — тест не проходит).
                BoundingBoxXYZ? viewBox = element.get_BoundingBox(view) ?? ToViewBox(element.get_BoundingBox(null), worldToView);
                if (viewBox is null)
                {
                    continue;
                }

                candidates.Add(new Candidate(
                    element.Id,
                    viewBox,
                    (element.Location as LocationCurve)?.Curve,
                    (element.Location as LocationPoint)?.Point));
            }

            return candidates;
        }

        // Модельный (мировой) бокс → AABB в системе координат вида (8 углов прямым transform).
        private static BoundingBoxXYZ? ToViewBox(BoundingBoxXYZ? worldBox, Transform worldToView)
        {
            if (worldBox is null)
            {
                return null;
            }

            XYZ min = worldBox.Min;
            XYZ max = worldBox.Max;
            double minX = double.MaxValue;
            double minY = double.MaxValue;
            double minZ = double.MaxValue;
            double maxX = double.MinValue;
            double maxY = double.MinValue;
            double maxZ = double.MinValue;

            for (int mask = 0; mask < 8; mask++)
            {
                XYZ corner = worldToView.OfPoint(new XYZ(
                    (mask & 1) == 0 ? min.X : max.X,
                    (mask & 2) == 0 ? min.Y : max.Y,
                    (mask & 4) == 0 ? min.Z : max.Z));
                minX = Math.Min(minX, corner.X);
                minY = Math.Min(minY, corner.Y);
                minZ = Math.Min(minZ, corner.Z);
                maxX = Math.Max(maxX, corner.X);
                maxY = Math.Max(maxY, corner.Y);
                maxZ = Math.Max(maxZ, corner.Z);
            }

            return new BoundingBoxXYZ { Min = new XYZ(minX, minY, minZ), Max = new XYZ(maxX, maxY, maxZ) };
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

    // Система координат вида: get_BoundingBox(view) возвращает бокс именно в ней, сюда же
    // переводится и центр шара — префильр самосогласован в одном пространстве.
    private static Transform CreateWorldToView(View view)
    {
        Transform frame = Transform.Identity;
        frame.BasisX = view.RightDirection;
        frame.BasisY = view.UpDirection;
        frame.BasisZ = view.ViewDirection;
        frame.Origin = view.Origin;
        return frame.Inverse;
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
