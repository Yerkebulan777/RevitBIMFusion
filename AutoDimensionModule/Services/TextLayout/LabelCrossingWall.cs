namespace AutoDimensionModule.Services.TextLayout;

internal readonly record struct CrossingWallBind(double MinAlong, double MaxAlong)
{
    internal static CrossingWallBind Open { get; } = new(double.NegativeInfinity, double.PositiveInfinity);

    internal bool Allows(double along)
    {
        double pad = LabelLayoutConfig.GeometryToleranceFt;
        return along >= MinAlong - pad && along <= MaxAlong + pad;
    }
}

internal static class LabelCrossingWall
{
    internal static CrossingWallBind Bind(
        IReadOnlyList<LayoutLabel> labels,
        int index,
        LabelBox staff,
        IReadOnlyList<LabelBox> obstacles,
        ref LabelRole role)
    {
        if (LabelClassifier.IsFit(labels[index]))
        {
            return CrossingWallBind.Open;
        }

        LayoutLabel label = labels[index];
        if (!TryWallSpan(label, staff, obstacles, out double wallMin, out double wallMax))
        {
            return CrossingWallBind.Open;
        }

        AlongEscape towardShort = AdjacentShortSides(labels, index);
        role = role with
        {
            Preferred = towardShort == AlongEscape.None ? AlongEscape.Both : towardShort,
            StayOnCrossingWall = true,
        };
        return new CrossingWallBind(
            (towardShort & AlongEscape.Negative) != 0 ? double.NegativeInfinity : wallMin,
            (towardShort & AlongEscape.Positive) != 0 ? double.PositiveInfinity : wallMax);
    }

    private static bool TryWallSpan(
        LayoutLabel label,
        LabelBox staff,
        IReadOnlyList<LabelBox> obstacles,
        out double wallMin,
        out double wallMax)
    {
        wallMin = double.PositiveInfinity;
        wallMax = double.NegativeInfinity;
        bool hit = false;
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (!obstacles[i].Intersects(staff) || !IsCrossing(obstacles[i], label))
            {
                continue;
            }

            AxisSpan(obstacles[i], label.Along, out double alongMin, out double alongMax);
            wallMin = Math.Min(wallMin, alongMin);
            wallMax = Math.Max(wallMax, alongMax);
            hit = true;
        }

        return hit;
    }

    private static bool IsCrossing(LabelBox box, LayoutLabel label)
    {
        AxisSpan(box, label.Along, out double alongMin, out double alongMax);
        AxisSpan(box, label.Normal, out double perpMin, out double perpMax);
        return (perpMax - perpMin) + LabelLayoutConfig.GeometryToleranceFt >= 2 * (alongMax - alongMin);
    }

    private static AlongEscape AdjacentShortSides(IReadOnlyList<LayoutLabel> labels, int index)
    {
        AlongEscape sides = AlongEscape.None;
        if (AdjacentIsShort(labels, index, -1))
        {
            sides |= AlongEscape.Negative;
        }

        if (AdjacentIsShort(labels, index, 1))
        {
            sides |= AlongEscape.Positive;
        }

        return sides;
    }

    private static bool AdjacentIsShort(IReadOnlyList<LayoutLabel> labels, int index, int step)
    {
        LayoutLabel current = labels[index];
        int neighbor = -1;
        int best = step > 0 ? int.MaxValue : int.MinValue;
        for (int i = 0; i < labels.Count; i++)
        {
            if (i == index || labels[i].ChainId != current.ChainId)
            {
                continue;
            }

            int sequence = labels[i].Sequence;
            if (step > 0 && sequence > current.Sequence && sequence < best)
            {
                best = sequence;
                neighbor = i;
            }
            else if (step < 0 && sequence < current.Sequence && sequence > best)
            {
                best = sequence;
                neighbor = i;
            }
        }

        return neighbor >= 0 && !LabelClassifier.IsFit(labels[neighbor]);
    }

    private static void AxisSpan(LabelBox box, LabelPoint axis, out double min, out double max)
    {
        double a = (box.MinX * axis.X) + (box.MinY * axis.Y);
        double b = (box.MaxX * axis.X) + (box.MinY * axis.Y);
        double c = (box.MinX * axis.X) + (box.MaxY * axis.Y);
        double d = (box.MaxX * axis.X) + (box.MaxY * axis.Y);
        min = Math.Min(Math.Min(a, b), Math.Min(c, d));
        max = Math.Max(Math.Max(a, b), Math.Max(c, d));
    }
}
