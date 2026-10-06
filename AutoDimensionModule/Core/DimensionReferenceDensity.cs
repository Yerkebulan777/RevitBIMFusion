using System.Globalization;

namespace AutoDimensionModule.Core;

// Плотность ряда размеров. Размер — отрезок между соседними гранями NewDimension (сегмент будущей цепочки).
// Плотный ряд: n = 1…MaxDimensionsInRow размеров подряд, каждый короче n · S (один < S, два < 2S, три < 3S, …).
// Ровно n · S — не плотный: три по 150 мм при S = 50.
// Шаг — для каждого ряда самый длинный / n, наименьший по линии: шаг < S ⇔ есть плотный ряд.
// Тесные — размеры, попавшие хоть в один плотный ряд: столько подписей не помещается. Каждый считается один раз.
// Длина линии и редкие участки не влияют; больше MaxDimensionsInRow размеров подряд не считается.
internal static class DimensionReferenceDensity
{
    private const int MaxDimensionsInRow = 5;

    internal readonly record struct Profile(double StepMm, int CrowdedCount)
    {
        public static Profile Empty => new(double.PositiveInfinity, 0);
    }

    // alongMm — положения граней вдоль линии, порядок любой. Совпавшие грани — размер нулевой длины.
    // Размер — целые мм, как его показывает Revit: футы дают 149,9999… и 150,0001… для стены 150 мм.
    // Меньше двух граней — шаг +∞, тесных нет.
    internal static Profile Measure(IReadOnlyList<double> alongMm, double criticalStepMm)
    {
        if (alongMm.Count < 2)
        {
            return Profile.Empty;
        }

        double[] along = [.. alongMm];
        Array.Sort(along);
        int segments = along.Length - 1;
        var sizes = new double[segments];
        for (int i = 0; i < segments; i++)
        {
            sizes[i] = Math.Round(along[i + 1] - along[i], MidpointRounding.AwayFromZero);
        }

        double step = double.PositiveInfinity;
        int crowded = 0;
        // Последний уже посчитанный тесный: ряды с большим началом не считают его ещё раз.
        int countedTo = -1;
        for (int start = 0; start < segments; start++)
        {
            double longest = 0;
            int denseTo = -1;
            for (int end = start; end < Math.Min(segments, start + MaxDimensionsInRow); end++)
            {
                longest = Math.Max(longest, sizes[end]);
                double rowStep = longest / (end - start + 1);
                step = Math.Min(step, rowStep);
                if (rowStep < criticalStepMm)
                {
                    denseTo = end;
                }
            }

            // Ряд start…denseTo плотный целиком: тесные в нём все, новые — после countedTo.
            int from = Math.Max(start, countedTo + 1);
            if (denseTo >= from)
            {
                crowded += denseTo - from + 1;
                countedTo = denseTo;
            }
        }

        return new Profile(step, crowded);
    }

    internal static Profile Measure(IReadOnlyList<double> alongMm)
        => Measure(alongMm, DimensionThresholds.CriticalDensityStepMm);

    internal static double StepMm(IReadOnlyList<double> alongMm) => Measure(alongMm).StepMm;

    // Лог и отчёт: целые мм, размеров нет — ∞.
    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
