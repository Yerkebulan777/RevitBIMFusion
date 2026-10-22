namespace GeometryUtils;

public static class OutsideIntervalMerge
{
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
