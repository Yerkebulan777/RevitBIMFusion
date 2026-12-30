using System.Globalization;
using AutoDimensionModule.Settings;

namespace AutoDimensionModule.Lines;

internal static class DimensionReferenceDensity
{
    internal const int MaxDimensionsInRow = 7;

    internal const double ShortDimensionMaxMm = 500;

    internal const double MinDimensionMm = 30;

    // MeanSegmentMm: first to last face / placed segments (≥ MinDimensionMm); ∞ with none, like StepMm.
    internal readonly record struct Profile(double StepMm, int CrowdedCount, double MeanSegmentMm = double.PositiveInfinity);

    internal static Profile MeasureSpacing(IReadOnlyList<double> alongMm, double criticalStepMm)
    {
        if (alongMm.Count < 2)
        {
            return new Profile(double.PositiveInfinity, 0);
        }

        double[] sorted = [.. alongMm];
        Array.Sort(sorted);
        int segments = sorted.Length - 1;
        var sizes = new double[segments];
        int placed = 0;
        for (int i = 0; i < segments; i++)
        {
            sizes[i] = Math.Round(sorted[i + 1] - sorted[i], MidpointRounding.AwayFromZero);
            placed += sizes[i] >= MinDimensionMm ? 1 : 0;
        }

        double step = SmoothedStep(sizes);
        var crowded = new bool[segments];
        int crowdedCount = 0;
        for (int start = 0; start < segments; start++)
        {
            double total = 0;
            int denseTo = -1;
            for (int end = start; end < Math.Min(segments, start + MaxDimensionsInRow); end++)
            {
                total += sizes[end];
                int count = end - start + 1;
                double rowStep = total / (count * count);
                if (rowStep < criticalStepMm)
                {
                    denseTo = end;
                }
            }

            for (int i = start; i <= denseTo; i++)
            {
                if (crowded[i])
                {
                    continue;
                }

                crowded[i] = true;
                crowdedCount++;
            }
        }

        double meanSegment = placed == 0 ? double.PositiveInfinity : (sorted[^1] - sorted[0]) / placed;
        return new Profile(step, crowdedCount, meanSegment);
    }

    // Average the worst row over cutoffs 500..599 mm. Only a distinct segment length
    // can change the rows, so ordinary chains need a single pass.
    private static double SmoothedStep(double[] sizes)
    {
        const int transitionMm = 100;
        const double end = ShortDimensionMaxMm + transitionMm;
        double weighted = 0;
        double limit = ShortDimensionMaxMm;
        while (limit < end)
        {
            double next = end;
            double worst = double.PositiveInfinity;
            double sum = 0;
            int count = 0;
            foreach (double size in sizes)
            {
                if (size < MinDimensionMm)
                {
                    continue;
                }

                if (size <= limit)
                {
                    sum += Math.Min(size, ShortDimensionMaxMm);
                    count++;
                    continue;
                }

                next = Math.Min(next, size);
                if (count > 0)
                {
                    worst = Math.Min(worst, sum / count);
                    sum = 0;
                    count = 0;
                }
            }

            if (count > 0)
            {
                worst = Math.Min(worst, sum / count);
            }

            if (double.IsPositiveInfinity(worst) || next == end && limit == ShortDimensionMaxMm)
            {
                return worst;
            }

            weighted += worst * (next - limit);
            limit = next;
        }

        return weighted / transitionMm;
    }

    internal static Profile MeasureSpacing(IReadOnlyList<double> alongMm) => MeasureSpacing(alongMm, DimensionThresholds.CriticalDensityStepMm);

    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
