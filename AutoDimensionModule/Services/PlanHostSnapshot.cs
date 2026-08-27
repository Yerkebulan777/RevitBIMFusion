using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Один снимок видимых стен и колонн активного вида: привязка границ (шаг 2.5),
// Id размеров (углы периметра и Outline помещений) и раскладка размерного текста.
// Пересечение хостов — нативный Outline на Cut Plane; параллель/перпендикуляр — отдельно.
internal sealed class PlanHostSnapshot
{
    private static readonly BuiltInCategory[] HostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    internal readonly record struct Host(
        ElementId Id,
        BoundingBoxXYZ ModelBox,
        PlanSectionOutline Section,
        IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> WallAxes,
        Curve? LocationCurve,
        XYZ? LocationPoint,
        bool IsWall);

    private readonly IReadOnlyList<Host> _hosts;
    private readonly double _cutElevation;

    private PlanHostSnapshot(IReadOnlyList<Host> hosts, double cutElevation)
    {
        _hosts = hosts;
        _cutElevation = cutElevation;
    }

    internal IReadOnlyList<Host> Hosts => _hosts;

    internal double CutElevation => _cutElevation;

    internal static PlanHostSnapshot Collect(ViewPlan view)
    {
        double cutElevation = PlanSectionOutline.Elevation(view);
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        var hosts = new List<Host>();
        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .WherePasses(new ElementMulticategoryFilter(HostCategories))
                     .WhereElementIsNotElementType())
        {
            BoundingBoxXYZ? modelBox = element.get_BoundingBox(view) ?? element.get_BoundingBox(null);
            if (modelBox is null)
            {
                continue;
            }

            Curve? locationCurve = (element.Location as LocationCurve)?.Curve;
            bool isWall = element is Wall;
            IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> axes = isWall
                ? CollectWallAxes((Wall)element, locationCurve, shortCurveTolerance)
                : [];
            hosts.Add(new Host(
                element.Id,
                modelBox,
                PlanSectionOutline.FromBoundingBox(modelBox, cutElevation),
                axes,
                locationCurve,
                (element.Location as LocationPoint)?.Point,
                isWall));
        }

        return new PlanHostSnapshot(hosts, cutElevation);
    }

    // Id: пересечение Outline ∪ стена строго перпендикулярна линии (колонна — без фильтра).
    internal IReadOnlyList<long> CollectPerpendicularIds(
        TopologyPoint start,
        TopologyPoint end,
        double alongMargin,
        double perpendicularMargin,
        TopologyPoint lineDirection)
    {
        PlanSectionOutline area = PlanSectionOutline.FromLine(start, end, alongMargin, perpendicularMargin, _cutElevation);
        var ids = new SortedSet<long>();
        foreach (Host host in _hosts)
        {
            if (!Hits(host, area, lineDirection))
            {
                continue;
            }

            _ = ids.Add(TopologyXyz.GetRawElementId(host.Id));
        }

        return [.. ids];
    }

    // Квадрат на каждом торце, наружу от линии — как PerimeterLineDimensionIds.CollectCorners.
    internal IReadOnlyList<long> CollectCornerIds(RoomLineCornerJoin.AxisSpan line, double extension)
    {
        if (extension <= 1e-9)
        {
            return [];
        }

        TopologyPoint start = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        TopologyPoint end = RoomLineCornerJoin.PointAt(line, line.AlongMax);
        var ids = new SortedSet<long>();
        AddCornerIds(ids, start, line.Direction.Negate(), line.Direction, extension);
        AddCornerIds(ids, end, line.Direction, line.Direction, extension);
        return [.. ids];
    }

    internal IReadOnlyList<PlanElementOutline> CollectObstacles(TopologyPoint dimensionDirection, DimensionTextSearchArea searchArea)
    {
        PlanSectionOutline area = PlanSectionOutline.FromWorldBox(searchArea.ToWorldBox(), _cutElevation);
        var outlines = new List<PlanElementOutline>();
        foreach (Host host in _hosts)
        {
            var outline = new PlanElementOutline(
                new TopologyPoint(host.ModelBox.Min.X, host.ModelBox.Min.Y),
                new TopologyPoint(host.ModelBox.Max.X, host.ModelBox.Max.Y));
            if (!host.Section.Intersects(area) || !Participates(host, dimensionDirection))
            {
                continue;
            }

            outlines.Add(outline);
        }

        return outlines;
    }

    private void AddCornerIds(
        SortedSet<long> ids,
        TopologyPoint origin,
        TopologyPoint outward,
        TopologyPoint lineDirection,
        double extension)
    {
        if (outward.IsZeroLength())
        {
            return;
        }

        TopologyPoint far = origin + (outward.Normalize() * extension);
        foreach (long id in CollectPerpendicularIds(origin, far, alongMargin: 0, perpendicularMargin: extension * 0.5, lineDirection))
        {
            _ = ids.Add(id);
        }
    }

    private static bool Hits(Host host, PlanSectionOutline area, TopologyPoint lineDirection)
    {
        if (host.Id == ElementId.InvalidElementId || !host.Section.Intersects(area))
        {
            return false;
        }

        return !host.IsWall || IsPerpendicularWall(host, lineDirection);
    }

    private static bool Participates(Host host, TopologyPoint dimensionDirection)
    {
        if (!host.IsWall)
        {
            return true;
        }

        foreach (RoomBoundaryPlanProbe.WallAxis axis in host.WallAxes)
        {
            if (PlanHostObstaclePolicy.IncludesWall(dimensionDirection, axis.End - axis.Start))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPerpendicularWall(Host host, TopologyPoint lineDirection)
    {
        TopologyPoint line = lineDirection.Normalize();
        foreach (RoomBoundaryPlanProbe.WallAxis axis in host.WallAxes)
        {
            TopologyPoint wall = (axis.End - axis.Start).Normalize();
            if (!wall.IsZeroLength() && SegmentMergePredicate.ArePerpendicular(line, wall))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> CollectWallAxes(Wall wall, Curve? locationCurve, double shortCurveTolerance)
    {
        if (locationCurve is null)
        {
            return [];
        }

        double halfWidth = BoundaryWeightResolver.IsCurtain(wall) ? 0 : wall.Width / 2.0;
        var axes = new List<RoomBoundaryPlanProbe.WallAxis>();
        foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(locationCurve, shortCurveTolerance))
        {
            axes.Add(new RoomBoundaryPlanProbe.WallAxis(
                TopologyXyz.ToTopologyPoint(start),
                TopologyXyz.ToTopologyPoint(end),
                halfWidth));
        }

        return axes;
    }
}
