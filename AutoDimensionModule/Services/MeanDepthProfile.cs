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

    internal static Result MeasureMeanDepth(IReadOnlyList<Span> boundary, double min, double max, double limit, double probeStep,
        IReadOnlyList<Span>? neighbours = null)
    {
        if (max <= min || (boundary.Count == 0 && neighbours is not { Count: > 0 }))
        {
            return new(double.PositiveInfinity);
        }

        int count = DimensionThresholds.CalculateProbePieceCount(max - min, probeStep, DimensionThresholds.MinAlongDepthProbeCount);
        double sum = 0;
        bool hit = neighbours is { Count: > 0 };
        List<double>? cuts = hit ? [] : null;
        double width = (max - min) / count;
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
            double capped = Math.Min(limit, depth);
            sum += cuts is null ? capped : AverageWithNeighbours(min + index * width, min + (index + 1) * width, capped, neighbours!, cuts);
        }

        return new(hit ? sum / count : double.PositiveInfinity);
    }

    // Keep the wall probe fixed for its cell. Only the covered fraction sees a nearer dimension.
    private static double AverageWithNeighbours(double left, double right, double depth, IReadOnlyList<Span> neighbours, List<double> cuts)
    {
        cuts.Clear();
        cuts.Add(left);
        cuts.Add(right);
        foreach (Span span in neighbours)
        {
            if (span.Min > left && span.Min < right)
            {
                cuts.Add(span.Min);
            }

            if (span.Max > left && span.Max < right)
            {
                cuts.Add(span.Max);
            }
        }

        cuts.Sort();
        double area = 0;
        for (int i = 1; i < cuts.Count; i++)
        {
            double start = cuts[i - 1];
            double end = cuts[i];
            double nearest = depth;
            foreach (Span span in neighbours)
            {
                if (span.Min < end && span.Max > start)
                {
                    nearest = Math.Min(nearest, span.InterpolateDepth((start + end) / 2));
                }
            }

            area += nearest * (end - start);
        }

        return area / (right - left);
    }
}
