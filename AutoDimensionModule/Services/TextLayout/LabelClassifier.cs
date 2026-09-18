namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelClassifier
{
    internal static bool IsFit(LayoutLabel label) => label.Length >= label.Width;

    internal static LabelRole[] Classify(IReadOnlyList<LayoutLabel> labels)
    {
        var roles = new LabelRole[labels.Count];
        var keys = new string[labels.Count];
        var order = new int[labels.Count];
        for (int i = 0; i < labels.Count; i++)
        {
            keys[i] = LabelCandidates.TextKey(labels[i]);
            order[i] = i;
        }

        Array.Sort(order, (left, right) =>
        {
            int chain = labels[left].ChainId.CompareTo(labels[right].ChainId);
            if (chain != 0)
            {
                return chain;
            }

            int sequence = labels[left].Sequence.CompareTo(labels[right].Sequence);
            if (sequence != 0)
            {
                return sequence;
            }

            int key = string.CompareOrdinal(keys[left], keys[right]);
            return key != 0 ? key : left.CompareTo(right);
        });

        int stackGroup = 0;
        int runStart = -1;
        int runCount = 0;
        int runChain = 0;
        int runChars = 0;

        void Flush()
        {
            if (runCount >= 2)
            {
                stackGroup++;
                for (int offset = 0; offset < runCount; offset++)
                {
                    int stacked = order[runStart + offset];
                    roles[stacked] = roles[stacked] with { StackGroupId = stackGroup };
                }
            }

            runStart = -1;
            runCount = 0;
        }

        for (int pos = 0; pos < order.Length; pos++)
        {
            int idx = order[pos];
            LayoutLabel label = labels[idx];
            roles[idx] = RoleOf(labels, order, pos);

            bool stackable = !IsFit(label) && label.CharCount >= 1;
            if (stackable && runCount > 0 && label.ChainId == runChain && label.CharCount == runChars)
            {
                runCount++;
                continue;
            }

            Flush();
            if (stackable)
            {
                runStart = pos;
                runCount = 1;
                runChain = label.ChainId;
                runChars = label.CharCount;
            }
        }

        Flush();
        return roles;
    }

    private static LabelRole RoleOf(IReadOnlyList<LayoutLabel> labels, int[] order, int pos)
    {
        int idx = order[pos];
        LayoutLabel label = labels[idx];
        if (IsFit(label))
        {
            return new LabelRole(LabelKind.Fit, AlongEscape.None);
        }

        bool atStart = pos == 0 || labels[order[pos - 1]].ChainId != label.ChainId;
        bool atEnd = pos == order.Length - 1 || labels[order[pos + 1]].ChainId != label.ChainId;
        AlongEscape escape = AlongEscape.None;
        if (atStart)
        {
            escape |= AlongEscape.Negative;
        }

        if (atEnd)
        {
            escape |= AlongEscape.Positive;
        }

        if (escape != AlongEscape.None)
        {
            return new LabelRole(LabelKind.TerminalShort, escape);
        }

        bool clustered = !IsFit(labels[order[pos - 1]]) || !IsFit(labels[order[pos + 1]]);
        // Группа: ближе к Fit или концу цепочки. Одиночный между Fit: длиннее сосед.
        AlongEscape preferred = clustered
            ? PreferredBoundary(
                NearestBoundaryAlong(labels, order, pos, -1),
                NearestBoundaryAlong(labels, order, pos, 1))
            : PreferredSide(labels[order[pos - 1]].Length, labels[order[pos + 1]].Length);
        return new LabelRole(LabelKind.InnerShort, AlongEscape.None, preferred);
    }

    private static AlongEscape PreferredSide(double left, double right)
    {
        if (left > right + LabelLayoutConfig.GeometryToleranceFt)
        {
            return AlongEscape.Negative;
        }

        if (right > left + LabelLayoutConfig.GeometryToleranceFt)
        {
            return AlongEscape.Positive;
        }

        return AlongEscape.Both;
    }

    private static AlongEscape PreferredBoundary(AlongReach left, AlongReach right)
    {
        if (!left.HitFit && !right.HitFit)
        {
            return AlongEscape.None;
        }

        AlongEscape side = PreferredSide(-left.Gap, -right.Gap);
        if (side != AlongEscape.Both || left.HitFit == right.HitFit)
        {
            return side;
        }

        return left.HitFit ? AlongEscape.Negative : AlongEscape.Positive;
    }

    private readonly record struct AlongReach(double Gap, bool HitFit);

    private static AlongReach NearestBoundaryAlong(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, int step)
    {
        LayoutLabel current = labels[order[pos]];
        double gap = 0;
        for (int i = pos + step; i >= 0 && i < order.Length; i += step)
        {
            LayoutLabel other = labels[order[i]];
            if (other.ChainId != current.ChainId)
            {
                return new AlongReach(gap, false);
            }

            int next = i + step;
            bool fit = IsFit(other);
            bool chainEdge = next < 0 || next >= order.Length || labels[order[next]].ChainId != current.ChainId;
            if (fit || chainEdge)
            {
                return new AlongReach(gap, fit);
            }

            gap += other.Length;
        }

        return new AlongReach(gap, false);
    }
}
