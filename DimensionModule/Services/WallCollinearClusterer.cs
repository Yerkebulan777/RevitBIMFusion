using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Группирует стены в колинеарные цепочки: сначала по направлению (горизонталь/вертикаль),
/// затем внутри направления — по перпендикулярному смещению (стены на одной прямой).</summary>
public static class WallCollinearClusterer
{
    // WHY: зазор больше этого (≈200 мм) считается разрывом между разными параллельными линиями фасада.
    // Меньше — стены считаются лежащими на одной прямой в пределах допуска модели.
    private const double CollinearGapMm = 200.0;

    public static List<(XYZ Direction, List<Wall> Walls)> Cluster(IList<Wall> walls, ILogger? logger = null)
    {
        List<(Wall Wall, XYZ Dir, XYZ Mid)> linear = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ dir = VectorHelper.CanonicalGridDirection(wl.Direction);
            XYZ mid = wl.Evaluate(0.5, true);
            linear.Add((wall, dir, mid));
        }

        // 1-й уровень: группировка по направлению (канонический вектор в XY).
        List<(XYZ Dir, List<(Wall Wall, XYZ Mid)> Group)> dirGroups = [];

        foreach ((Wall Wall, XYZ Dir, XYZ Mid) item in linear)
        {
            int idx = dirGroups.FindIndex(g => VectorHelper.IsParallel(g.Dir, item.Dir));
            if (idx >= 0)
            {
                dirGroups[idx].Group.Add((item.Wall, item.Mid));
            }
            else
            {
                dirGroups.Add((item.Dir, [(item.Wall, item.Mid)]));
            }
        }

        double gap = UnitManager.MmToFoot(CollinearGapMm);
        List<(XYZ Direction, List<Wall> Walls)> result = [];

        foreach ((XYZ? dir, List<(Wall Wall, XYZ Mid)>? group) in dirGroups)
        {
            // 2-й уровень: внутри направления режем на колинеарные группы по смещению вдоль
            // перпендикуляра к направлению — стены с близким смещением лежат на одной прямой.
            var perp = new XYZ(-dir.Y, dir.X, 0);

            var ordered = group
                .Select(e => (e.Wall, Offset: e.Mid.DotProduct(perp)))
                .OrderBy(e => e.Offset)
                .ToList();

            List<Wall> current = [];
            double currentOffset = ordered.Count > 0 ? ordered[0].Offset : 0;

            foreach ((Wall? wall, double offset) in ordered)
            {
                if (current.Count > 0 && Math.Abs(offset - currentOffset) > gap)
                {
                    result.Add((dir, current));
                    current = [];
                }

                if (current.Count == 0)
                {
                    currentOffset = offset;
                }

                current.Add(wall);
            }

            if (current.Count > 0)
            {
                result.Add((dir, current));
            }

            logger?.LogDebug(
                "Direction [{X:F2},{Y:F2}]: {Groups} collinear groups, sizes {Sizes}",
                dir.X,
                dir.Y,
                result.Count == 0 ? 0 : result.Count,
                string.Join("/", result.Where(r => VectorHelper.IsParallel(r.Direction, dir)).Select(r => r.Walls.Count)));
        }

        logger?.LogInformation(
            "Clustered {Walls} walls into {Groups} collinear groups",
            linear.Count,
            result.Count);

        return result;
    }
}
