using System.Globalization;

namespace AutoDimensionModule.Core;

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
        for (int i = 0; i < segments; i++)
        {
            sizes[i] = Math.Round(sorted[i + 1] - sorted[i], MidpointRounding.AwayFromZero);
        }

        // Step = total length of a row of short dimensions / n; a row is consecutive dimensions up to ShortDimensionMaxMm, the worst row wins.
        // Dimensions under MinDimensionMm are never placed, so they are skipped: neither counted nor breaking the row.
        double step = double.PositiveInfinity;
        double rowTotal = 0;
        int rowCount = 0;
        int placed = 0;
        for (int i = 0; i < segments; i++)
        {
            double size = sizes[i];
            placed += size >= MinDimensionMm ? 1 : 0;
            if (size > ShortDimensionMaxMm)
            {
                if (rowCount > 0)
                {
                    step = Math.Min(step, rowTotal / rowCount);
                    rowTotal = 0;
                    rowCount = 0;
                }
            }
            else if (size >= MinDimensionMm)
            {
                rowTotal += size;
                rowCount++;
            }
        }

        if (rowCount > 0)
        {
            step = Math.Min(step, rowTotal / rowCount);
        }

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

    internal static Profile MeasureSpacing(IReadOnlyList<double> alongMm) => MeasureSpacing(alongMm, DimensionThresholds.CriticalDensityStepMm);

    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
