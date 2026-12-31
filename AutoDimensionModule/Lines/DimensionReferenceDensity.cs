using System.Globalization;
using AutoDimensionModule.Settings;

namespace AutoDimensionModule.Lines;

internal static class DimensionReferenceDensity
{
    internal const int MaxDimensionsInRow = 7;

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

        double step = WorstRowStep(sizes);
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

    // Worst window total / count² across placed segments (≥ MinDimensionMm), up to MaxDimensionsInRow in a row.
    private static double WorstRowStep(double[] sizes)
    {
        double[] placed = Array.FindAll(sizes, static s => s >= MinDimensionMm);
        double worst = double.PositiveInfinity;
        for (int start = 0; start < placed.Length; start++)
        {
            double total = 0;
            int limit = Math.Min(placed.Length, start + MaxDimensionsInRow);
            for (int end = start; end < limit; end++)
            {
                total += placed[end];
                int count = end - start + 1;
                worst = Math.Min(worst, total / (count * count));
            }
        }

        return worst;
    }

    internal static Profile MeasureSpacing(IReadOnlyList<double> alongMm) => MeasureSpacing(alongMm, DimensionThresholds.CriticalDensityStepMm);

    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
