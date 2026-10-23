using System.Globalization;

namespace AutoDimensionModule.Core;

internal static class DimensionReferenceDensity
{
    internal const int MaxDimensionsInRow = 7;

    internal readonly record struct Profile(double StepMm, int CrowdedCount);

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

        double step = double.PositiveInfinity;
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
                step = Math.Min(step, rowStep);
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

        return new Profile(step, crowdedCount);
    }

    internal static Profile MeasureSpacing(IReadOnlyList<double> alongMm) => MeasureSpacing(alongMm, DimensionThresholds.CriticalDensityStepMm);

    internal static double CalculateSpacingMm(IReadOnlyList<double> alongMm) => MeasureSpacing(alongMm).StepMm;

    internal static string FormatMm(double stepMm)
        => double.IsPositiveInfinity(stepMm) ? "∞" : stepMm.ToString("0", CultureInfo.InvariantCulture);
}
