using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class MeanDepthProfile
{
    internal readonly record struct Span(double Min, double Max, double Start, double End, long Obstacle = 0)
    {
        internal double InterpolateDepth(double along) => double.IsPositiveInfinity(Start) ? Start : Start + (End - Start) * (along - Min) / (Max - Min);
    }

    internal readonly record struct Result(double Depth, long Obstacle);

    // Probe in the middle of each equal piece; Crowding samples the same points.
    internal static double ProbeAlong(double min, double max, int count, int index)
    {
        int safeCount = Math.Max(1, count);
        return min + (index + 0.5) * (max - min) / safeCount;
    }

    // Exact nearest depth per obstacle over [min, max], no probes: a narrow obstacle between probes or washed out by the mean still counts.
    internal static Dictionary<long, double> MeasureNearestByObstacle(IReadOnlyList<Span> boundary, double min, double max)
    {
        var nearest = new Dictionary<long, double>();
        foreach (Span span in boundary)
        {
            double start = Math.Max(min, span.Min);
            double finish = Math.Min(max, span.Max);
            if (finish <= start)
            {
                continue;
            }

            // Depth is linear along the span, so its minimum is at one of the clipped ends.
            double depth = Math.Max(0, Math.Min(span.InterpolateDepth(start), span.InterpolateDepth(finish)));
            if (!nearest.TryGetValue(span.Obstacle, out double have) || depth < have)
            {
                nearest[span.Obstacle] = depth;
            }
        }

        return nearest;
    }

    internal static Result MeasureMeanDepth(IReadOnlyList<Span> boundary, double min, double max, double limit, double probeStep)
    {
        if (max <= min || boundary.Count == 0)
        {
            return new(double.PositiveInfinity, -1);
        }

        int count = DimensionThresholds.CalculateProbePieceCount(max - min, probeStep, DimensionThresholds.MinAlongDepthProbeCount);
        double sum = 0;
        double nearest = double.PositiveInfinity;
        long obstacle = -1;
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

                double hit = Math.Max(0, span.InterpolateDepth(along));
                depth = Math.Min(depth, hit);
                if (hit < nearest)
                {
                    nearest = hit;
                    obstacle = span.Obstacle;
                }
            }

            sum += Math.Min(limit, depth);
        }

        return new(obstacle < 0 ? double.PositiveInfinity : sum / count, obstacle);
    }
}
