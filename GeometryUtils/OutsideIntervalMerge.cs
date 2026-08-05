namespace GeometryUtils;

/// <summary>
/// Объединяет подряд идущие <c>true</c>-пробы в интервалы параметра оси [0, <paramref name="length"/>].
/// Чистая геометрия без Revit-зависимости: дискретный обход проб (cell-шаг flood) → непрерывные
/// отрезки оси, на которых подтверждена «наружность». Применяется в PerimeterElementFinder, чтобы
/// отдавать в контур не полную ось стены (которая может пересекать здание), а только её наружные участки.
/// </summary>
public static class OutsideIntervalMerge
{
    /// <summary>
    /// Каждая проба <paramref name="samples"/>[i] представляет отрезок оси длиной <c>length/samples.Length</c>:
    /// параметр <c>i * length/n</c> … <c>(i+1) * length/n</c>. Подряд идущие <c>true</c> сливаются в один интервал.
    /// </summary>
    /// <param name="samples">Булевы пробы вдоль оси (true = «снаружи»).</param>
    /// <param name="length">Полная длина оси; каждая проба покрывает <c>length/n</c>.</param>
    /// <returns>Список полуоткрытых интервалов [From, To] параметра вдоль оси; пусто, если проб нет или все false.</returns>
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
}
