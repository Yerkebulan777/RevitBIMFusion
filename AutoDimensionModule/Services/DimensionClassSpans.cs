using GeometryUtils;

namespace AutoDimensionModule.Services;

internal readonly record struct DimensionClassSpan(TopologyPoint Start, TopologyPoint End, bool IsShort);

// Центр сегмента проецируется на размерную линию: глиф может стоять с зазором TEXT_DIST_TO_LINE.
internal static class DimensionClassSpans
{
    internal static IReadOnlyList<DimensionClassSpan> Collect(
        TopologyPoint lineOrigin,
        TopologyPoint along,
        IReadOnlyList<DimensionTextLayoutSegment> segments,
        double width)
    {
        if (segments.Count == 0)
        {
            return [];
        }

        TopologyPoint unit = along.IsZeroLength() ? new TopologyPoint(1, 0) : along.Normalize();
        List<DimensionTextLayoutSegment> ordered = [.. segments];
        ordered.Sort((left, right) =>
            Project(left.Center, lineOrigin, unit).CompareTo(Project(right.Center, lineOrigin, unit)));

        var spans = new List<DimensionClassSpan>();
        int i = 0;
        while (i < ordered.Count)
        {
            int first = i;
            bool isShort = ordered[i].Length < width;
            i++;
            if (isShort)
            {
                while (i < ordered.Count && ordered[i].Length < width)
                {
                    i++;
                }
            }

            DimensionTextLayoutSegment startSegment = ordered[first];
            DimensionTextLayoutSegment endSegment = ordered[i - 1];
            double start = Project(startSegment.Center, lineOrigin, unit) - (startSegment.Length / 2);
            double end = Project(endSegment.Center, lineOrigin, unit) + (endSegment.Length / 2);
            spans.Add(new DimensionClassSpan(lineOrigin + (unit * start), lineOrigin + (unit * end), isShort));
        }

        return spans;
    }

    private static double Project(TopologyPoint point, TopologyPoint origin, TopologyPoint unit) =>
        (point - origin).Dot(unit);
}
