using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Один снимок видимых стен и колонн активного вида: привязка границ (шаг 2.5),
// Id размеров (Outline-полоса периметра и помещений) и раскладка размерного текста.
// Id и текст — нативный Outline.Intersects на общем слое cut ± 5 фут. Стена ещё параллельна или перпендикулярна линии.
internal sealed class PlanHostSnapshot(IReadOnlyList<PlanHostSnapshot.Host> hosts, double cutElevation)
{
    private static readonly BuiltInCategory[] HostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    internal readonly record struct Host(
        ElementId Id,
        BoundingBoxXYZ ViewBox,
        Outline Section,
        IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> WallAxes,
        Curve? LocationCurve,
        XYZ? LocationPoint,
        bool IsWall);

    internal IReadOnlyList<Host> Hosts { get; } = hosts;

    internal double CutElevation { get; } = cutElevation;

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
                PlanOutline.FromXy(viewBox.Min.X, viewBox.Min.Y, viewBox.Max.X, viewBox.Max.Y, cutElevation),
                axes,
                locationCurve,
                (element.Location as LocationPoint)?.Point,
                isWall));
        }

        return new PlanHostSnapshot(hosts, cutElevation);
    }

    // Id: пересечение Outline-полосы 150 мм во все стороны. Колонна — только Outline;
    // стена ещё параллельна или перпендикулярна линии. SortedSet. Периметр (до offset) и шаг 7.
    internal IReadOnlyList<long> CollectOutlineIds(RoomLineCornerJoin.AxisSpan line, double pad)
    {
        if (pad <= 1e-9)
        {
            return [];
        }

        var area = PlanOutline.FromLine(
            RoomLineCornerJoin.PointAt(line, line.AlongMin, CutElevation),
            RoomLineCornerJoin.PointAt(line, line.AlongMax, CutElevation),
            pad,
            pad,
            CutElevation);
        var ids = new SortedSet<long>();
        foreach (Host host in Hosts)
        {
            if (host.Id == ElementId.InvalidElementId || !Hits(host, area, line.Direction))
            {
                continue;
            }

            _ = ids.Add(ElementIdHelper.GetRaw(host.Id));
        }

        return [.. ids];
    }

    internal List<Outline> CollectObstacles(XYZ dimensionDirection)
    {
        var outlines = new List<Outline>();
        foreach (Host host in Hosts)
        {
            if (host.IsWall && !Participates(host, dimensionDirection))
            {
                continue;
            }

            outlines.Add(host.Section);
        }

        return outlines;
    }

    private static bool Hits(Host host, Outline area, XYZ lineDirection) =>
        host.Section.Intersects(area, 0) && (!host.IsWall || Participates(host, lineDirection));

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

        XYZ end = origin + direction.Normalize();
        axes.Add(new RoomBoundaryPlanProbe.WallAxis(origin, end));
    }
}
