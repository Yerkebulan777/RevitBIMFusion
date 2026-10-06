using System.Globalization;

namespace AutoDimensionModule.Core;

// Плотность ряда размеров. Размер — отрезок между соседними гранями NewDimension (сегмент будущей цепочки).
// Ряд растёт от каждого размера: n = 1, 2, … MaxDimensionsInRow размеров подряд.
// Плотный ряд — средняя длина короче n · S (один < S, два в среднем < 2S, три < 3S, …, семь < 7S):
// 150, 100, 150 — среднее 133 < 150, плотный. Ровно n · S — не плотный: три по 150 мм при S = 50.
// Длинный размер входит в ряд и поднимает среднее: 40, 1000, 100, 100, 100 — 268, ряд из пяти не плотный.
// Шаг — для каждого ряда среднее / n, наименьший по линии: шаг < S ⇔ есть плотный ряд.
// Тесные — размеры, попавшие хоть в один плотный ряд: столько подписей не помещается. Каждый считается один раз.
// Тесных больше нуля — линия критически плотная: жадная склейка (10) такую склейку отбрасывает.
// Длина линии и редкие участки не влияют; больше MaxDimensionsInRow размеров подряд не считается.
internal static class DimensionReferenceDensity
{
    internal const int MaxDimensionsInRow = 7;

    // CrowdedCount — тесные размеры линии. IsCritical — линия критически плотная: тесные есть ⇔ StepMm < S.
    internal readonly record struct Profile(double StepMm, int CrowdedCount)
    {
        public bool IsCritical => IsCriticalCount(CrowdedCount);
    }

    // Единственное определение «критически плотная» по числу тесных: Profile и DimLineScore.
    internal static bool IsCriticalCount(int crowdedCount) => crowdedCount > 0;

    // alongMm — положения граней вдоль линии, порядок любой. Совпавшие грани — размер нулевой длины.
    // Размер — целые мм, как его показывает Revit: футы дают 149,9999… и 150,0001… для стены 150 мм.
    // Меньше двух граней — шаг +∞, тесных нет.
    internal static Profile Measure(IReadOnlyList<double> alongMm, double criticalStepMm)
    {
        if (alongMm.Count < 2)
        {
            return new Profile(double.PositiveInfinity, 0);
        }

        double[] sorted = [.. alongMm];
        Array.Sort(sorted);
        int segments = sorted.Length - 1;
        var sizes = new double[segments];
        for (int i = 0; i < segments; i++)
        {
            sizes[i] = Math.Round(sorted[i + 1] - sorted[i], MidpointRounding.AwayFromZero);
        }

        double step = double.PositiveInfinity;
        int crowded = 0;
        // Последний уже посчитанный тесный: ряды с большим началом не считают его ещё раз.
        int countedTo = -1;
        for (int start = 0; start < segments; start++)
        {
            double total = 0;
            int denseTo = -1;
            for (int end = start; end < Math.Min(segments, start + MaxDimensionsInRow); end++)
            {
                total += sizes[end];
                int count = end - start + 1;
                // Среднее / n < S — средняя длина < n · S.
                double rowStep = total / (count * count);
                step = Math.Min(step, rowStep);
                if (rowStep < criticalStepMm)
                {
                    denseTo = end;
                }
            }

            // Ряд start…denseTo плотный целиком: тесные в нём все, новые — после countedTo.
            crowded += Math.Max(0, denseTo - Math.Max(start, countedTo + 1) + 1);
            countedTo = Math.Max(countedTo, denseTo);
        }

        return new Profile(step, crowded);
    }

    internal static Profile Measure(IReadOnlyList<double> alongMm) => Measure(alongMm, DimensionThresholds.CriticalDensityStepMm);

    internal static double StepMm(IReadOnlyList<double> alongMm) => Measure(alongMm).StepMm;

    // Лог и отчёт: целые мм, размеров нет — ∞.
    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
