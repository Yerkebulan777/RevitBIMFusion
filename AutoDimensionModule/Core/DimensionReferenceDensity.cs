using System.Globalization;

namespace AutoDimensionModule.Core;

// Шаг плотности линии. Размер — отрезок между соседними гранями NewDimension (сегмент будущей цепочки).
// Для каждых n = 1…MaxDimensionsInRow размеров подряд — самый длинный из них / n; шаг плотности — наименьшее такое число.
// Порог S: «n размеров подряд, каждый не длиннее n · S» — это шаг плотности ≤ S.
// Длина линии и редкие участки шаг не меняют; больше MaxDimensionsInRow размеров подряд не считается.
internal static class DimensionReferenceDensity
{
    private const int MaxDimensionsInRow = 5;

    // alongMm — положения граней вдоль линии, порядок любой. Совпавшие грани — размер нулевой длины.
    // Размер — целые мм, как его показывает Revit: футы дают 149,9999… и 150,0001… для стены 150 мм.
    // Меньше двух граней — +∞ (размеров нет).
    internal static double StepMm(IReadOnlyList<double> alongMm)
    {
        double[] along = [.. alongMm];
        Array.Sort(along);
        int segments = along.Length - 1;
        double step = double.PositiveInfinity;
        for (int start = 0; start < segments; start++)
        {
            double longest = 0;
            for (int end = start; end < Math.Min(segments, start + MaxDimensionsInRow); end++)
            {
                longest = Math.Max(longest, Math.Round(along[end + 1] - along[end], MidpointRounding.AwayFromZero));
                step = Math.Min(step, longest / (end - start + 1));
            }
        }

        return step;
    }

    // Лог и отчёт: целые мм, размеров нет — ∞.
    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
