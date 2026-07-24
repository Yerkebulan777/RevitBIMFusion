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

    public static List<(XYZ Direction, List<Element> Elements)> Cluster(IList<Element> elements, ILogger? logger = null)
    {
        List<(Element Element, XYZ Dir, XYZ Mid)> linear = [];

        foreach (Element element in elements)
        {
            if (element.Location is not LocationCurve locationCurve || locationCurve.Curve is not Line line)
            {
                continue;
            }

            XYZ dir = VectorHelper.CanonicalGridDirection(line.Direction);
            XYZ mid = line.Evaluate(0.5, true);
            linear.Add((element, dir, mid));
        }

        // 1-й уровень: группировка по направлению (канонический вектор в XY).
        List<(XYZ Dir, List<(Element Element, XYZ Mid)> Group)> dirGroups = [];

        foreach ((Element Element, XYZ Dir, XYZ Mid) item in linear)
        {
            int idx = dirGroups.FindIndex(g => VectorHelper.IsParallel(g.Dir, item.Dir));
            if (idx >= 0)
            {
                dirGroups[idx].Group.Add((item.Element, item.Mid));
            }
            else
            {
                dirGroups.Add((item.Dir, [(item.Element, item.Mid)]));
            }
        }

        double gap = UnitManager.MmToFoot(CollinearGapMm);
        List<(XYZ Direction, List<Element> Elements)> result = [];

        foreach ((XYZ? dir, List<(Element Element, XYZ Mid)>? group) in dirGroups)
        {
            // 2-й уровень: внутри направления режем на колинеарные группы по смещению вдоль
            // перпендикуляра к направлению — элементы с близким смещением лежат на одной прямой.
            var perp = new XYZ(-dir.Y, dir.X, 0);

            var ordered = group
                .Select(e => (e.Element, Offset: e.Mid.DotProduct(perp)))
                .OrderBy(e => e.Offset)
                .ToList();

            List<Element> current = [];
            double currentOffset = ordered.Count > 0 ? ordered[0].Offset : 0;
            // Локальный счётчик подгрупп для этого направления — для корректного Debug-лога.
            var dirSubgroups = new List<int>();

            foreach ((Element? element, double offset) in ordered)
            {
                if (current.Count > 0 && Math.Abs(offset - currentOffset) > gap)
                {
                    dirSubgroups.Add(current.Count);
                    result.Add((dir, current));
                    current = [];
                }

                if (current.Count == 0)
                {
                    currentOffset = offset;
                }

                current.Add(element);
            }

            if (current.Count > 0)
            {
                dirSubgroups.Add(current.Count);
                result.Add((dir, current));
            }

            logger?.LogDebug(
                "Direction [{X:F2},{Y:F2}]: {Groups} collinear groups, sizes {Sizes}",
                dir.X,
                dir.Y,
                dirSubgroups.Count,
                string.Join("/", dirSubgroups));
        }

        logger?.LogInformation(
            "Clustered {Elements} linear elements into {Groups} collinear groups",
            linear.Count,
            result.Count);

        return result;
    }
}
