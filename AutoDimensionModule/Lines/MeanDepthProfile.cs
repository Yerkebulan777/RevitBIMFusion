using AutoDimensionModule.Settings;


namespace AutoDimensionModule.Lines;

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

    // On each interval the closest depth is linear, so its midpoint gives the exact mean.
    internal static double WeightedGap(List<Span> spans, double min, double max, double limit)
    {
        if (max <= min || spans.Count == 0)
        {
            return double.PositiveInfinity;
        }

        spans.RemoveAll(span => span.Start >= limit && span.End >= limit);
        if (spans.Count == 0)
        {
            return limit;
        }

        spans.Add(new(min, max, limit, limit));
        List<double> cuts = new(2 * spans.Count);
        bool hasSlope = false;
        for (int i = 0; i < spans.Count; i++)
        {
            Span a = spans[i];
            cuts.Add(a.Min);
            cuts.Add(a.Max);
            hasSlope |= a.Start != a.End;
            if (!hasSlope)
            {
                continue;
            }

            for (int j = 0; j < i; j++)
            {
                Span b = spans[j];
                double left = Math.Max(a.Min, b.Min);
                double right = Math.Min(a.Max, b.Max);
                if (left >= right || (a.Start == a.End && b.Start == b.End))
                {
                    continue;
                }

                double first = a.InterpolateDepth(left) - b.InterpolateDepth(left);
                double last = a.InterpolateDepth(right) - b.InterpolateDepth(right);
                if (first * last < 0)
                {
                    cuts.Add(left + (right - left) * (first / (first - last)));
                }
            }
        }

        cuts.Sort();
        double area = 0;
        for (int i = 1; i < cuts.Count; i++)
        {
            double start = cuts[i - 1];
            double end = cuts[i];
            if (end <= start)
            {
                continue;
            }

            double mid = (start + end) / 2;
            double nearest = limit;
            foreach (Span span in spans)
            {
                if (mid >= span.Min && mid < span.Max)
                {
                    nearest = Math.Min(nearest, span.InterpolateDepth(mid));
                }
            }

            area += nearest * (end - start);
        }

        return area / (max - min);
    }
}
