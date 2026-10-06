using System.Globalization;

namespace AutoDimensionModule.Core;

// Плотность ряда размеров. Размер — отрезок между соседними гранями NewDimension (сегмент будущей цепочки).
// Плотный ряд: n = 1…MaxDimensionsInRow коротких размеров подряд, средняя длина короче n · S
// (один < S, два в среднем < 2S, три < 3S, …, семь < 7S): 150, 100, 150 — среднее 133 < 150, плотный.
// Ровно n · S — не плотный: три по 150 мм при S = 50. Короткий — короче MaxDimensionsInRow · S:
// длинный размер в ряд не входит и не тянет среднее (40, 900, 100, 100, 100 — 900 не тесный).
// Шаг — для каждого ряда max(среднее / n, самый длинный / MaxDimensionsInRow), наименьший по линии: шаг < S ⇔ есть плотный ряд.
// Тесные — размеры, попавшие хоть в один плотный ряд: столько подписей не помещается. Каждый считается один раз.
// Длина линии и редкие участки не влияют; больше MaxDimensionsInRow размеров подряд не считается.
internal static class DimensionReferenceDensity
{
    private const int MaxDimensionsInRow = 7;

    // Key — одна и та же грань у разных линий (у грани Revit — хост и центр, DimensionReferenceCounter).
    internal readonly record struct Face(double AlongMm, string Key);

    // Crowded — ключи тесных размеров: пара ключей граней, порядок граней не важен.
    internal readonly record struct Profile(double StepMm, IReadOnlyCollection<string> Crowded)
    {
        public int CrowdedCount => Crowded.Count;
    }

    // Порядок любой. Совпавшие грани — размер нулевой длины.
    // Размер — целые мм, как его показывает Revit: футы дают 149,9999… и 150,0001… для стены 150 мм.
    // Меньше двух граней — шаг +∞, тесных нет.
    internal static Profile Measure(IReadOnlyList<Face> faces, double criticalStepMm)
    {
        var crowded = new HashSet<string>(StringComparer.Ordinal);
        if (faces.Count < 2)
        {
            return new Profile(double.PositiveInfinity, crowded);
        }

        Face[] sorted = [.. faces];
        Array.Sort(sorted, static (a, b) => a.AlongMm.CompareTo(b.AlongMm));
        int segments = sorted.Length - 1;
        var sizes = new double[segments];
        for (int i = 0; i < segments; i++)
        {
            sizes[i] = Math.Round(sorted[i + 1].AlongMm - sorted[i].AlongMm, MidpointRounding.AwayFromZero);
        }

        double step = double.PositiveInfinity;
        // Последний уже записанный тесный: ряды с большим началом не пишут его ещё раз.
        int countedTo = -1;
        for (int start = 0; start < segments; start++)
        {
            double total = 0;
            double longest = 0;
            int denseTo = -1;
            for (int end = start; end < Math.Min(segments, start + MaxDimensionsInRow); end++)
            {
                total += sizes[end];
                longest = Math.Max(longest, sizes[end]);
                int count = end - start + 1;
                // Среднее / n < S — средняя длина < n · S; самый длинный / 7 < S — все короткие.
                double rowStep = Math.Max(total / (count * count), longest / MaxDimensionsInRow);
                step = Math.Min(step, rowStep);
                if (rowStep < criticalStepMm)
                {
                    denseTo = end;
                }
            }

            // Ряд start…denseTo плотный целиком: тесные в нём все, новые — после countedTo.
            for (int i = Math.Max(start, countedTo + 1); i <= denseTo; i++)
            {
                crowded.Add(SegmentKey(sorted[i].Key, sorted[i + 1].Key));
            }

            countedTo = Math.Max(countedTo, denseTo);
        }

        return new Profile(step, crowded);
    }

    internal static Profile Measure(IReadOnlyList<Face> faces) => Measure(faces, DimensionThresholds.CriticalDensityStepMm);

    // Без граней Revit: ключ грани — её положение вдоль линии.
    internal static Profile Measure(IReadOnlyList<double> alongMm, double criticalStepMm)
        => Measure([.. alongMm.Select(static along => new Face(along, along.ToString("R", CultureInfo.InvariantCulture)))], criticalStepMm);

    internal static double StepMm(IReadOnlyList<double> alongMm) => Measure(alongMm, DimensionThresholds.CriticalDensityStepMm).StepMm;

    // 10: склейка хуже пары, если тесных у неё больше, чем разных тесных у пары. Общий тесный размер пары — один раз:
    // сумма посчитала бы его дважды и пропустила бы новые тесные. pairCrowded — разных тесных у пары, для лога.
    internal static bool Worsens(
        IReadOnlyCollection<string> joined,
        IReadOnlyCollection<string> left,
        IReadOnlyCollection<string> right,
        out int pairCrowded)
    {
        var pair = new HashSet<string>(left, StringComparer.Ordinal);
        pair.UnionWith(right);
        pairCrowded = pair.Count;
        return joined.Count > pairCrowded;
    }

    // Лог и отчёт: целые мм, размеров нет — ∞.
    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);

    // Линия склейки может идти в обратную сторону: пара ключей не зависит от порядка граней.
    private static string SegmentKey(string first, string second)
        => string.CompareOrdinal(first, second) <= 0 ? first + "|" + second : second + "|" + first;
}
