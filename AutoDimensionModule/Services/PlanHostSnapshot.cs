using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Один снимок видимых стен и колонн активного вида: привязка границ (шаг 2.5),
// Id размеров (Outline-полоса периметра и помещений) и раскладка размерного текста.
// Id — нативный Outline на Cut Plane, без фильтра ориентации.
// Текст — Outline.Intersects и ось хоста строго параллельна или перпендикулярна размерной линии.
internal sealed class PlanHostSnapshot
{
    private static readonly BuiltInCategory[] HostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    internal readonly record struct Host(
        ElementId Id,
        BoundingBoxXYZ ViewBox,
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

    internal static PlanHostSnapshot Collect(ViewPlan view, double cutElevation)
    {
        double shortCurveTolerance = view.Document.Application.ShortCurveTolerance;
        var hosts = new List<Host>();
        foreach (Element element in new FilteredElementCollector(view.Document, view.Id)
                     .WherePasses(new ElementMulticategoryFilter(HostCategories))
                     .WhereElementIsNotElementType())
        {
            BoundingBoxXYZ? viewBox = element.get_BoundingBox(view);
            if (viewBox is null)
            {
                continue;
            }

            Curve? locationCurve = (element.Location as LocationCurve)?.Curve;
            bool isWall = element is Wall;
            IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> axes = element switch
            {
                Wall => CollectCurveAxes(locationCurve, shortCurveTolerance, cutElevation),
                FamilyInstance column => CollectColumnAxes(column, locationCurve, shortCurveTolerance, cutElevation),
                _ => [],
            };
            hosts.Add(new Host(
                element.Id,
                viewBox,
                PlanSectionOutline.FromBoundingBox(viewBox, cutElevation),
                axes,
                locationCurve,
                (element.Location as LocationPoint)?.Point,
                isWall));
        }

        return new PlanHostSnapshot(hosts, cutElevation);
    }

    // Id: пересечение Outline-полосы 150 мм во все стороны — любой хост (стена любой ориентации, колонна).
    // Уникальные Id — SortedSet. Периметр (до offset) и помещения (шаг 7) зовут этот метод.
    internal IReadOnlyList<long> CollectOutlineIds(RoomLineCornerJoin.AxisSpan line, double pad)
    {
        if (pad <= 1e-9)
        {
            return [];
        }

        PlanSectionOutline area = PlanSectionOutline.FromLine(
            RoomLineCornerJoin.PointAt(line, line.AlongMin, _cutElevation),
            RoomLineCornerJoin.PointAt(line, line.AlongMax, _cutElevation),
            pad,
            pad,
            _cutElevation);
        var ids = new SortedSet<long>();
        foreach (Host host in _hosts)
        {
            if (host.Id == ElementId.InvalidElementId || !host.Section.Intersects(area))
            {
                continue;
            }

            _ = ids.Add(ElementIdHelper.GetRaw(host.Id));
        }

        return [.. ids];
    }

    internal IReadOnlyList<PlanElementOutline> CollectObstacles(XYZ dimensionDirection, DimensionTextSearchArea searchArea)
    {
        PlanElementOutline worldBox = searchArea.ToWorldBox();
        PlanSectionOutline area = PlanSectionOutline.FromWorldBox(worldBox, _cutElevation);
        var outlines = new List<PlanElementOutline>();
        foreach (Host host in _hosts)
        {
            if (!host.Section.Intersects(area) || !Participates(host, dimensionDirection))
            {
                continue;
            }

            XYZ min = new(host.ViewBox.Min.X, host.ViewBox.Min.Y, _cutElevation);
            XYZ max = new(host.ViewBox.Max.X, host.ViewBox.Max.Y, _cutElevation);
            outlines.Add(new PlanElementOutline(min, max));
        }

        return outlines;
    }

    private static bool Participates(Host host, XYZ dimensionDirection)
    {
        foreach (RoomBoundaryPlanProbe.WallAxis axis in host.WallAxes)
        {
            XYZ hostDirection = axis.End - axis.Start;
            if (LineDimensionWitness.IncludesHost(dimensionDirection, hostDirection))
            {
                return true;
            }
        }

        return false;
    }

    private static IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> CollectColumnAxes(
        FamilyInstance column,
        Curve? locationCurve,
        double shortCurveTolerance,
        double cutElevation)
    {
        IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> fromCurve = CollectCurveAxes(locationCurve, shortCurveTolerance, cutElevation);
        if (fromCurve.Count > 0)
        {
            return fromCurve;
        }

        Transform transform = column.GetTransform();
        XYZ origin = new(transform.Origin.X, transform.Origin.Y, cutElevation);
        var axes = new List<RoomBoundaryPlanProbe.WallAxis>(2);
        AddPlanAxis(axes, origin, transform.BasisX);
        AddPlanAxis(axes, origin, transform.BasisY);
        return axes;
    }

    private static IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> CollectCurveAxes(
        Curve? locationCurve,
        double shortCurveTolerance,
        double cutElevation)
    {
        if (locationCurve is null)
        {
            return [];
        }

        var axes = new List<RoomBoundaryPlanProbe.WallAxis>();
        foreach ((XYZ start, XYZ end) in CurveHelper.TessellateSegments(locationCurve, shortCurveTolerance))
        {
            XYZ cutStart = new(start.X, start.Y, cutElevation);
            XYZ cutEnd = new(end.X, end.Y, cutElevation);
            axes.Add(new RoomBoundaryPlanProbe.WallAxis(cutStart, cutEnd));
        }

        return axes;
    }

    private static void AddPlanAxis(
        List<RoomBoundaryPlanProbe.WallAxis> axes,
        XYZ origin,
        XYZ basis)
    {
        XYZ direction = new(basis.X, basis.Y, 0);
        if (direction.GetLength() <= 1e-9)
        {
            return;
        }

        axes.Add(new RoomBoundaryPlanProbe.WallAxis(origin, origin + direction.Normalize()));
    }
}
