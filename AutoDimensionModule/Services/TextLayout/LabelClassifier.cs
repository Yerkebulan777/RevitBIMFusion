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

            // Начало цепочки уходит наружу, к своему краю, — в столбик к концу не встаёт.
            bool stackable = !IsFit(label) && label.CharCount >= 1 && roles[idx].Escape != AlongEscape.Negative;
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
        if (!atStart && !atEnd)
        {
            return new LabelRole(LabelKind.InnerShort, AlongEscape.None, AlongEscape.Positive);
        }

        // Одиночный размер — обе стороны. Край цепочки — наружу, к своему краю: начало назад, конец вперёд.
        AlongEscape escape = atStart && atEnd ? AlongEscape.Both : atStart ? AlongEscape.Negative : AlongEscape.Positive;
        return new LabelRole(LabelKind.TerminalShort, escape);
    }
}
