namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelWallSection
{
    internal static List<(double A, double B)> SubtractOpening(
        IReadOnlyList<(double A, double B)> spans,
        XyBox box,
        LabelPoint axis,
        double gap)
    {
        double first = new LabelPoint(box.MinX, box.MinY).Dot(axis);
        double second = new LabelPoint(box.MaxX, box.MaxY).Dot(axis);
        double third = new LabelPoint(box.MinX, box.MaxY).Dot(axis);
        double fourth = new LabelPoint(box.MaxX, box.MinY).Dot(axis);
        double gapFrom = Math.Min(Math.Min(first, second), Math.Min(third, fourth)) - gap;
        double gapTo = Math.Max(Math.Max(first, second), Math.Max(third, fourth)) + gap;
        var kept = new List<(double A, double B)>(spans.Count + 1);
        foreach ((double A, double B) in spans)
        {
            if (gapTo <= A || gapFrom >= B)
            {
                kept.Add((A, B));
                continue;
            }

            if (gapFrom > A)
            {
                kept.Add((A, gapFrom));
            }

            if (gapTo < B)
            {
                kept.Add((gapTo, B));
            }
        }

        return kept;
    }
}
