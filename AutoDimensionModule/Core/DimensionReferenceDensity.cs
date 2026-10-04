namespace AutoDimensionModule.Core;

// Плотность граней NewDimension, отрезки на погонный метр: отрезок между соседними гранями размазан по своей длине (1 / шаг).
// Пик — самое плотное окно вдоль линии: плотный участок длинной линии не тонет в её длине.
internal static class DimensionReferenceDensity
{
    internal static double OfSpacing(double spacingMm) => 1000 / spacingMm;

    // alongMm — положения граней вдоль линии, порядок любой. Окно — windowMm, частичный отрезок входит долей длины.
    // Грани укладываются в окно — все отрезки на окно: короткая линия не плотнее окна. Меньше двух граней или окно ≤ 0 — 0.
    internal static double PeakPerMetre(IReadOnlyList<double> alongMm, double windowMm)
    {
        if (alongMm.Count < 2 || windowMm <= 0)
        {
            return 0;
        }

        double[] along = [.. alongMm.OrderBy(static value => value)];
        double first = along[0];
        double last = along[^1];
        if (last - first <= windowMm)
        {
            return (along.Length - 1) * 1000 / windowMm;
        }

        // Покрытие кусочно-линейно по началу окна: максимум — когда край окна на грани.
        double peak = 0;
        foreach (double edge in along)
        {
            peak = Math.Max(peak, Segments(along, Math.Min(edge, last - windowMm), windowMm));
            peak = Math.Max(peak, Segments(along, Math.Max(edge - windowMm, first), windowMm));
        }

        return peak * 1000 / windowMm;
    }

    // Сколько отрезков в [start; start + windowMm]. Отрезок нулевой длины (совпавшие грани) — целиком, если внутри.
    private static double Segments(double[] along, double start, double windowMm)
    {
        double end = start + windowMm;
        double count = 0;
        for (int i = 0; i + 1 < along.Length; i++)
        {
            double left = along[i];
            double right = along[i + 1];
            if (right < start || left > end)
            {
                continue;
            }

            double length = right - left;
            count += length <= 0 ? 1 : (Math.Min(right, end) - Math.Max(left, start)) / length;
        }

        return count;
    }
}
