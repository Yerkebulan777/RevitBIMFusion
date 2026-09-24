namespace AutoDimensionModule.Services.TextLayout;

// Край цепочки — первый или последний сегмент всей цепочки: короткий ищет место сперва вдоль размерной линии (TerminalShort).
// Группа — подряд идущие короткие между длинными или краями цепочки; край группы — её сегмент со стороны продольного
// направления: ставится в группе первым и задаёт колонку столбика, но вдоль линии не ищет, если он не край цепочки.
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

        for (int first = 0; first < order.Length;)
        {
            int end = first + 1;
            while (end < order.Length && labels[order[end]].ChainId == labels[order[first]].ChainId)
            {
                end++;
            }

            ClassifyChain(labels, order, first, end, roles);
            first = end;
        }

        AssignStackGroups(labels, order, roles);
        return roles;
    }

    private static void ClassifyChain(IReadOnlyList<LayoutLabel> labels, int[] order, int first, int end, LabelRole[] roles)
    {
        int count = end - first;
        for (int groupStart = first; groupStart < end;)
        {
            if (IsFit(labels[order[groupStart]]))
            {
                roles[order[groupStart]] = new LabelRole(LabelKind.Fit, AlongEscape.None);
                groupStart++;
                continue;
            }

            int groupEnd = groupStart + 1;
            while (groupEnd < end && !IsFit(labels[order[groupEnd]]))
            {
                groupEnd++;
            }

            bool atChainStart = groupStart == first;
            bool atChainEnd = groupEnd == end;
            for (int pos = groupStart; pos < groupEnd; pos++)
            {
                int index = pos - first;
                roles[order[pos]] = RoleOf(index, count, GroupDirection(atChainStart, atChainEnd, index, count));
            }

            groupStart = groupEnd;
        }
    }

    // Группа у начала цепочки — к началу, вслед за краем цепочки; у конца и в середине — к концу.
    // Цепочка целиком из коротких делится пополам: первая половина — к началу, середина и вторая — к концу.
    private static AlongEscape GroupDirection(bool atChainStart, bool atChainEnd, int index, int count)
    {
        if (atChainStart && atChainEnd)
        {
            return (2 * index) + 1 < count ? AlongEscape.Negative : AlongEscape.Positive;
        }

        return atChainStart ? AlongEscape.Negative : AlongEscape.Positive;
    }

    private static LabelRole RoleOf(int index, int count, AlongEscape toward)
    {
        if (count == 1)
        {
            return new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
        }

        if (index == 0 || index == count - 1)
        {
            return new LabelRole(LabelKind.TerminalShort, toward);
        }

        return new LabelRole(LabelKind.InnerShort, AlongEscape.None, toward);
    }

    // Столбик — подряд короткие одной группы с одним направлением и одинаковым числом символов.
    private static void AssignStackGroups(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles)
    {
        int stackGroup = 0;
        int runStart = -1;
        int runCount = 0;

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
            bool stackable = !IsFit(label) && label.CharCount >= 1;
            if (stackable && runCount > 0)
            {
                int lead = order[runStart];
                if (label.ChainId == labels[lead].ChainId
                    && label.CharCount == labels[lead].CharCount
                    && roles[idx].AlongPreference == roles[lead].AlongPreference)
                {
                    runCount++;
                    continue;
                }
            }

            Flush();
            if (stackable)
            {
                runStart = pos;
                runCount = 1;
            }
        }

        Flush();
    }
}
