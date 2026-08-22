namespace GeometryUtils;

/// <summary>
/// Объединяет подряд идущие true-пробы в интервалы параметра оси [0, length].
/// Чистая геометрия без Revit-зависимости: дискретный обход проб (cell-шаг flood) → непрерывные
/// отрезки оси, на которых подтверждена «наружность». Применяется в PerimeterElementFinder, чтобы
/// отдавать в контур не полную ось стены (которая может пересекать здание), а только её наружные участки.
/// </summary>
public static class OutsideIntervalMerge
{
    /// <summary>
    /// Каждая проба samples[i] представляет отрезок оси длиной length/samples.Length:
    /// параметр i * length/n … (i+1) * length/n. Подряд идущие true сливаются в один интервал.
    /// samples — булевы пробы вдоль оси (true = «снаружи»); length — полная длина оси, каждая проба
    /// покрывает length/n. Результат — список полуоткрытых интервалов [From, To] параметра вдоль оси;
    /// пусто, если проб нет или все false.
    /// </summary>
    public static IReadOnlyList<(double From, double To)> FromRuns(bool[] samples, double length)
    {
        var intervals = new List<(double From, double To)>();

        if (samples is null || samples.Length == 0 || length <= 0)
        {
            return intervals;
        }

        int count = samples.Length;
        double perSample = length / count;

        int runStart = -1;
        for (int index = 0; index < count; index++)
        {
            if (samples[index])
            {
                if (runStart < 0)
                {
                    runStart = index;
                }
            }
            else if (runStart >= 0)
            {
                intervals.Add((runStart * perSample, index * perSample));
                runStart = -1;
            }
        }

        if (runStart >= 0)
        {
            intervals.Add((runStart * perSample, length));
        }

        return intervals;
    }

    /// <summary>
    /// Пустой список — ось нигде не выходит наружу (вся длина — «зазор»).
    /// Иначе true, если между интервалами или по торцам оси есть разрыв &gt; gapThreshold.
    /// </summary>
    public static bool HasLargeInteriorGap(
        IReadOnlyList<(double From, double To)> intervals,
        double length,
        double gapThreshold)
    {
        if (intervals is null || intervals.Count == 0)
        {
            return true;
        }

        double prevEnd = 0;

        foreach ((double from, double to) in intervals)
        {
            if (from - prevEnd > gapThreshold)
            {
                return true;
            }

            prevEnd = to;
        }

        return length - prevEnd > gapThreshold;
    }
}
