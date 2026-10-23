namespace AutoDimensionModule.Services;

internal sealed class MeanDepthProfile
{
    internal readonly record struct Span(double Min, double Max, double Start, double End, int Obstacle = 0)
    {
        internal double InterpolateDepth(double along) => double.IsPositiveInfinity(Start) ? Start : Start + (End - Start) * (along - Min) / (Max - Min);
    }

    internal readonly record struct Result(double Depth, int Obstacle);

    private List<Span> _spans = [];
    private List<Span> _nextSpans = [];

    internal Result MeasureMeanDepth(IReadOnlyList<Span> boundary, double min, double max, double limit)
    {
        _spans.Clear();
        if (max <= min)
        {
            return new(double.PositiveInfinity, -1);
        }

        _spans.Add(new(min, max, double.PositiveInfinity, double.PositiveInfinity, -1));
        for (int index = 0; index < boundary.Count; index++)
        {
            Span span = boundary[index];
            if (span.Max > span.Min)
            {
                OverlayNearestDepth(span);
            }
        }

        double area = 0;
        double nearest = double.PositiveInfinity;
        int obstacle = -1;
        foreach (Span span in _spans)
        {
            double depth = (span.Start + span.End) / 2;
            double low = Math.Min(span.Start, span.End);
            double high = Math.Max(span.Start, span.End);
            double limitedDepth;
            if (low >= limit)
            {
                limitedDepth = limit;
            }
            else if (high <= 0)
            {
                limitedDepth = 0;
            }
            else
            {
                limitedDepth = depth;
                if (low < 0)
                {
                    limitedDepth += low * low / (2 * (high - low));
                }

                if (high > limit)
                {
                    double excess = high - limit;
                    limitedDepth -= excess * excess / (2 * (high - low));
                }
            }

            area += (span.Max - span.Min) * limitedDepth;
            if (depth < nearest)
            {
                nearest = depth;
                obstacle = span.Obstacle;
            }
        }

        return new(obstacle < 0 ? double.PositiveInfinity : area / (max - min), obstacle);
    }

    private void OverlayNearestDepth(Span incoming)
    {
        _nextSpans.Clear();
        foreach (Span span in _spans)
        {
            double start = Math.Max(span.Min, incoming.Min);
            double end = Math.Min(span.Max, incoming.Max);
            if (end <= start)
            {
                _nextSpans.Add(span);
                continue;
            }

            double from = span.InterpolateDepth(start) - incoming.InterpolateDepth(start);
            double to = span.InterpolateDepth(end) - incoming.InterpolateDepth(end);
            if (from <= 0 && to <= 0)
            {
                _nextSpans.Add(span);
                continue;
            }

            if (span.Min < start)
            {
                _nextSpans.Add(span with { Max = start, End = span.InterpolateDepth(start) });
            }

            if (double.IsPositiveInfinity(from) || from * to >= 0)
            {
                Span chosen = from + to >= 0 ? incoming : span;
                _nextSpans.Add(new(start, end, chosen.InterpolateDepth(start), chosen.InterpolateDepth(end), chosen.Obstacle));
            }
            else
            {
                double cross = start + (end - start) * from / (from - to);
                Span first = from > 0 ? incoming : span;
                Span last = to > 0 ? incoming : span;
                _nextSpans.Add(new(start, cross, first.InterpolateDepth(start), first.InterpolateDepth(cross), first.Obstacle));
                _nextSpans.Add(new(cross, end, last.InterpolateDepth(cross), last.InterpolateDepth(end), last.Obstacle));
            }

            if (span.Max > end)
            {
                _nextSpans.Add(span with { Min = end, Start = span.InterpolateDepth(end) });
            }
        }

        (_spans, _nextSpans) = (_nextSpans, _spans);
    }
}
