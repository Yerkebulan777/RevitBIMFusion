using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class MeanDepthProfile
{
    internal readonly record struct Span(double Min, double Max, double Start, double End)
    {
        internal double InterpolateDepth(double along) => double.IsPositiveInfinity(Start) ? Start : Start + (End - Start) * (along - Min) / (Max - Min);
    }

    internal readonly record struct Result(double Depth);

    // Probe in the middle of each equal piece; Crowding samples the same points.
    internal static double ProbeAlong(double min, double max, int count, int index)
    {
        int safeCount = Math.Max(1, count);
        return min + (index + 0.5) * (max - min) / safeCount;
    }

    internal static Result MeasureMeanDepth(IReadOnlyList<Span> boundary, double min, double max, double limit, double probeStep)
    {
        if (max <= min || boundary.Count == 0)
        {
            return new(double.PositiveInfinity);
        }

        int count = DimensionThresholds.CalculateProbePieceCount(max - min, probeStep, DimensionThresholds.MinAlongDepthProbeCount);
        double sum = 0;
        bool hit = false;
        for (int index = 0; index < count; index++)
        {
            double along = ProbeAlong(min, max, count, index);
            double depth = double.PositiveInfinity;
            for (int wallIndex = 0; wallIndex < boundary.Count; wallIndex++)
            {
                Span span = boundary[wallIndex];
                if (along < span.Min || along >= span.Max)
                {
                    continue;
                }

                depth = Math.Min(depth, Math.Max(0, span.InterpolateDepth(along)));
            }

            hit |= depth < double.PositiveInfinity;
            sum += Math.Min(limit, depth);
        }

        return new(hit ? sum / count : double.PositiveInfinity);
    }
}
