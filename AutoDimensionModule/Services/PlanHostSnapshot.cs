using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Один снимок видимых стен и колонн активного вида: привязка границ комнат (шаг 2.5),
// Id размеров (углы периметра и Outline помещений) и раскладка размерного текста.
internal sealed class PlanHostSnapshot
{
    private static readonly BuiltInCategory[] HostCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
    ];

    internal readonly record struct Host(ElementId Id, BoundingBoxXYZ ModelBox, IReadOnlyList<RoomBoundaryPlanProbe.WallAxis> WallAxes, Curve? LocationCurve, XYZ? LocationPoint, bool IsWall);

    private readonly IReadOnlyList<Host> _hosts;

    private PlanHostSnapshot(IReadOnlyList<Host> hosts) => _hosts = hosts;

    internal IReadOnlyList<Host> Hosts => _hosts;

    internal static PlanHostSnapshot Collect(ViewPlan view)
    {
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
                axes,
                locationCurve,
                (element.Location as LocationPoint)?.Point,
                isWall));
        }

        return new PlanHostSnapshot(hosts);
    }

    internal IReadOnlyList<DimensionIdSearchHost> ToSearchHosts()
    {
        var hosts = new List<DimensionIdSearchHost>(_hosts.Count);
        foreach (Host host in _hosts)
        {
            TopologyPoint[] directions = [];
            if (host.IsWall)
            {
                directions = new TopologyPoint[host.WallAxes.Count];
                for (int index = 0; index < host.WallAxes.Count; index++)
                {
                    directions[index] = host.WallAxes[index].End - host.WallAxes[index].Start;
                }
            }

            hosts.Add(new DimensionIdSearchHost(
                TopologyXyz.GetRawElementId(host.Id),
                new PlanElementOutline(
                    new TopologyPoint(host.ModelBox.Min.X, host.ModelBox.Min.Y),
                    new TopologyPoint(host.ModelBox.Max.X, host.ModelBox.Max.Y)),
                directions,
                host.IsWall));
        }

        return hosts;
    }

    internal IReadOnlyList<PlanElementOutline> CollectObstacles(TopologyPoint dimensionDirection, DimensionTextSearchArea searchArea)
    {
        var outlines = new List<PlanElementOutline>();
        foreach (Host host in _hosts)
        {
            var outline = new PlanElementOutline(
                new TopologyPoint(host.ModelBox.Min.X, host.ModelBox.Min.Y),
                new TopologyPoint(host.ModelBox.Max.X, host.ModelBox.Max.Y));
            if (!searchArea.Intersects(outline) || !Participates(host, dimensionDirection))
            {
                continue;
            }

            outlines.Add(outline);
        }

        return outlines;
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
