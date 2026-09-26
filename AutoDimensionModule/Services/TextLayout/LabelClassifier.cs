namespace AutoDimensionModule.Services.TextLayout;

// Край цепочки — первый или последний сегмент всей цепочки: короткий ищет место сперва вдоль размерной линии (TerminalShort).
// Группа — подряд идущие короткие между длинными или краями цепочки; она расходится от своего центра в обе стороны.
// Край половины — её сегмент со стороны направления: ставится первым и задаёт колонку столбика, но вдоль линии не ищет,
// если он не край цепочки.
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
        for (int chainFirst = 0, chainLast; chainFirst < order.Length; chainFirst = chainLast)
        {
            int chainId = labels[order[chainFirst]].ChainId;
            chainLast = chainFirst;
            while (chainLast < order.Length && labels[order[chainLast]].ChainId == chainId)
            {
                chainLast++;
            }

            for (int groupFirst = chainFirst, groupLast; groupFirst < chainLast; groupFirst = groupLast)
            {
                groupLast = groupFirst + 1;
                if (IsFit(labels[order[groupFirst]]))
                {
                    roles[order[groupFirst]] = new LabelRole(LabelKind.Fit, AlongEscape.None);
                    continue;
                }

                while (groupLast < chainLast && !IsFit(labels[order[groupLast]]))
                {
                    groupLast++;
                }

                ClassifyGroup(labels, order, roles, chainFirst, chainLast, groupFirst, groupLast);
                stackGroup = StackGroup(labels, order, roles, groupFirst, groupLast, stackGroup);
            }
        }

        return roles;
    }

    // Группа расходится от своего центра: первая половина — к началу, вторая — к концу. Край цепочки — всегда наружу.
    // Средний нечётной группы идёт к соседу с тем же числом символов (встаёт с ним столбиком), иначе — от центра цепочки.
    private static void ClassifyGroup(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, int chainFirst, int chainLast, int groupFirst, int groupLast)
    {
        int count = groupLast - groupFirst;
        for (int pos = groupFirst; pos < groupLast; pos++)
        {
            int idx = order[pos];
            bool chainStart = pos == chainFirst;
            bool chainEnd = pos == chainLast - 1;
            if (chainStart && chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
                continue;
            }

            if (chainStart || chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, chainStart ? AlongEscape.Negative : AlongEscape.Positive);
                continue;
            }

            int half = (2 * (pos - groupFirst)) + 1 - count;
            AlongEscape toward = half != 0
                ? (half < 0 ? AlongEscape.Negative : AlongEscape.Positive)
                : MiddleToward(labels, order, pos, chainFirst, chainLast, groupFirst, groupLast);
            roles[idx] = new LabelRole(LabelKind.InnerShort, AlongEscape.None, toward);
        }
    }

    private static AlongEscape MiddleToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, int chainFirst, int chainLast, int groupFirst, int groupLast)
    {
        bool prevSame = pos > groupFirst && SameChars(labels[order[pos - 1]], labels[order[pos]]);
        bool nextSame = pos < groupLast - 1 && SameChars(labels[order[pos + 1]], labels[order[pos]]);
        if (prevSame != nextSame)
        {
            return prevSame ? AlongEscape.Negative : AlongEscape.Positive;
        }

        // Ровно в центре цепочки — к концу.
        int fromCenter = (2 * (pos - chainFirst)) + 1 - (chainLast - chainFirst);
        return fromCenter < 0 ? AlongEscape.Negative : AlongEscape.Positive;
    }

    private static bool SameChars(LayoutLabel left, LayoutLabel right) => left.CharCount > 0 && left.CharCount == right.CharCount;

    // Столбик — подряд короткие одной группы с одним направлением и одинаковым числом символов.
    private static int StackGroup(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, int groupFirst, int groupLast, int stackGroup)
    {
        for (int pos = groupFirst + 1; pos < groupLast; pos++)
        {
            int prev = order[pos - 1];
            int idx = order[pos];
            if (!SameChars(labels[prev], labels[idx]) || roles[prev].AlongPreference != roles[idx].AlongPreference)
            {
                continue;
            }

            if (roles[prev].StackGroupId == 0)
            {
                stackGroup++;
                roles[prev] = roles[prev] with { StackGroupId = stackGroup };
            }

            roles[idx] = roles[idx] with { StackGroupId = roles[prev].StackGroupId };
        }

        return stackGroup;
    }
}
