using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Группирует линейные элементы периметра в коллинеарные цепочки для dimension.</summary>
public static class WallCollinearClusterer
{
    public static List<(XYZ Direction, List<Element> Elements)> Cluster(IList<Element> elements, ILogger? logger = null)
    {
        List<(Element Element, XYZ Direction, XYZ Mid)> linear = [];

        foreach (Element element in elements)
        {
            if (element.Location is not LocationCurve locationCurve || locationCurve.Curve is not Line line)
            {
                continue;
            }

            XYZ direction = VectorHelper.CanonicalGridDirection(line.Direction);
            XYZ mid = line.Evaluate(0.5, true);
            linear.Add((element, direction, mid));
        }

        List<(XYZ Direction, List<(Element Element, XYZ Mid)> Group)> directionGroups = [];

        foreach ((Element element, XYZ direction, XYZ mid) in linear)
        {
            int index = directionGroups.FindIndex(group => VectorHelper.IsParallel(group.Direction, direction));

            if (index >= 0)
            {
                directionGroups[index].Group.Add((element, mid));
            }
            else
            {
                directionGroups.Add((direction, [(element, mid)]));
            }
        }

        double gap = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterCollinearGapMm);
        List<(XYZ Direction, List<Element> Elements)> result = [];

        foreach ((XYZ direction, List<(Element Element, XYZ Mid)> group) in directionGroups)
        {
            XYZ perpendicular = new(-direction.Y, direction.X, 0);

            List<(Element Element, double Offset)> ordered = [.. group
                .Select(item => (Element: item.Element, Offset: item.Mid.DotProduct(perpendicular)))
                .OrderBy(item => item.Offset)];

            List<Element> current = [];
            double currentOffset = ordered.Count > 0 ? ordered[0].Offset : 0;
            var subgroupSizes = new List<int>();

            foreach ((Element element, double offset) in ordered)
            {
                if (current.Count > 0 && Math.Abs(offset - currentOffset) > gap)
                {
                    subgroupSizes.Add(current.Count);
                    result.Add((direction, current));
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
                subgroupSizes.Add(current.Count);
                result.Add((direction, current));
            }

            logger?.LogDebug(
                "Периметр направление [{X:F2},{Y:F2}]: {Groups} групп, размеры {Sizes}",
                direction.X,
                direction.Y,
                subgroupSizes.Count,
                string.Join("/", subgroupSizes));
        }

        logger?.LogInformation(
            "Шаг 1b: кластеризация {LinearCount} линейных → {GroupCount} collinear-групп",
            linear.Count,
            result.Count);

        return result;
    }
}
