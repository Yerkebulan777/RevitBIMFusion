using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>Непрямоугольность 0…1: доля площади минимального охватывающего прямоугольника, не занятая помещением.</summary>
public static class RoomShapeComplexity
{
    /// <summary>Наибольшая петля — внешний контур, остальные — отверстия. Вырожденный контур не даёт поправку.</summary>
    public static double From(IReadOnlyList<IReadOnlyList<XYZ>> loops)
    {
        IReadOnlyList<XYZ>? outer = null;
        double outerArea = 0;
        double totalArea = 0;
        foreach (IReadOnlyList<XYZ> loop in loops)
        {
            if (loop.Count < 3)
            {
                continue;
            }

            XYZ origin = loop[0];
            // Локальные координаты не теряют площадь при больших координатах модели.
            XYZ[] local = [.. loop.Select(point => new XYZ(point.X - origin.X, point.Y - origin.Y, 0))];
            if (local.Any(static point => double.IsNaN(point.X) || double.IsInfinity(point.X)
                || double.IsNaN(point.Y) || double.IsInfinity(point.Y)))
            {
                return 0;
            }

            double area = Math.Abs(PlanarMath.SignedArea(local));
            totalArea += area;
            if (area > outerArea)
            {
                outerArea = area;
                outer = local;
            }
        }

        if (outer is null || outerArea <= 0)
        {
            return 0;
        }

        double roomArea = (2 * outerArea) - totalArea;
        List<XYZ> hull = ConvexHull(outer);
        if (roomArea <= 0 || hull.Count < 3)
        {
            return 0;
        }

        double rectangleArea = MinimumRectangleArea(hull);
        return rectangleArea > 0 ? Math.Max(0, Math.Min(1, 1 - (roomArea / rectangleArea))) : 0;
    }

    // Монотонная оболочка: O(n log n), повторные и коллинеарные точки не остаются.
    private static List<XYZ> ConvexHull(IReadOnlyList<XYZ> points)
    {
        XYZ[] sorted = [.. points.OrderBy(static point => point.X).ThenBy(static point => point.Y)];
        var hull = new List<XYZ>(2 * sorted.Length);
        foreach (XYZ point in sorted)
        {
            Append(point, 0);
        }

        int lowerCount = hull.Count;
        for (int index = sorted.Length - 2; index >= 0; index--)
        {
            Append(sorted[index], lowerCount - 1);
        }

        hull.RemoveAt(hull.Count - 1);
        return hull;

        void Append(XYZ point, int floor)
        {
            while (hull.Count >= floor + 2
                && PlanarMath.CrossZ(hull[^1] - hull[^2], point - hull[^1]) <= 0)
            {
                hull.RemoveAt(hull.Count - 1);
            }

            hull.Add(point);
        }
    }

    // Четыре опоры вращающихся калиперов идут только вперёд по оболочке: O(h).
    private static double MinimumRectangleArea(IReadOnlyList<XYZ> hull)
    {
        int alongMax = 0;
        int alongMin = 0;
        int acrossMax = 0;
        int acrossMin = 0;
        double best = double.PositiveInfinity;
        for (int edge = 0; edge < hull.Count; edge++)
        {
            XYZ direction = (hull[(edge + 1) % hull.Count] - hull[edge]).Normalize();
            XYZ normal = new(-direction.Y, direction.X, 0);
            if (edge == 0)
            {
                alongMax = Extreme(direction);
                alongMin = Extreme(direction.Negate());
                acrossMax = Extreme(normal);
                acrossMin = Extreme(normal.Negate());
            }
            else
            {
                alongMax = Advance(alongMax, direction);
                alongMin = Advance(alongMin, direction.Negate());
                acrossMax = Advance(acrossMax, normal);
                acrossMin = Advance(acrossMin, normal.Negate());
            }

            double width = (hull[alongMax] - hull[alongMin]).DotProduct(direction);
            double height = (hull[acrossMax] - hull[acrossMin]).DotProduct(normal);
            best = Math.Min(best, width * height);
        }

        return best;

        int Extreme(XYZ direction)
        {
            int bestIndex = 0;
            for (int index = 1; index < hull.Count; index++)
            {
                if (hull[index].DotProduct(direction) > hull[bestIndex].DotProduct(direction))
                {
                    bestIndex = index;
                }
            }

            return bestIndex;
        }

        int Advance(int index, XYZ direction)
        {
            for (int count = 0; count < hull.Count; count++)
            {
                int next = (index + 1) % hull.Count;
                if (hull[next].DotProduct(direction) < hull[index].DotProduct(direction))
                {
                    break;
                }

                index = next;
            }

            return index;
        }
    }
}
