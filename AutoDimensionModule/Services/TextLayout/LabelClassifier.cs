namespace AutoDimensionModule.Services.TextLayout;

// Край цепочки ищет место вдоль линии. Группа коротких расходится от своего центра.
// Край половины задаёт столбик и вдоль линии не ищет, если это не край цепочки.
// Одиночный между длинными — в обе стороны; при равенстве — к более длинному соседу.
internal static class LabelClassifier
{
    // [First, Last).
    private readonly record struct Span(int First, int Last)
    {
        internal int Count => Last - First;

        // Первая половина — к началу, вторая — к концу; ровно в центре — None.
        internal AlongDirection HalfOf(int pos)
        {
            int offset = (2 * (pos - First)) + 1 - Count;
            return offset < 0 ? AlongDirection.Negative : offset > 0 ? AlongDirection.Positive : AlongDirection.None;
        }
    }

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
                    roles[order[groupFirst]] = new LabelRole(LabelKind.Fit, AlongDirection.None);
                    continue;
                }

                while (groupLast < chainLast && !IsFit(labels[order[groupLast]]))
                {
                    groupLast++;
                }

                var group = new Span(groupFirst, groupLast);
                ClassifyGroup(labels, order, roles, new Span(chainFirst, chainLast), group);
                AssignStackColumns(labels, order, roles, group, ref stackGroup);
            }
        }

        return roles;
    }

    // От центра группы. Край цепочки — наружу. Середина нечётной — OddMiddleToward.
    // Одиночный между длинными — в обе стороны, при равенстве к более длинному соседу.
    private static void ClassifyGroup(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span chain, Span group)
    {
        for (int pos = group.First; pos < group.Last; pos++)
        {
            int idx = order[pos];
            bool chainStart = pos == chain.First;
            bool chainEnd = pos == chain.Last - 1;
            if (chainStart && chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.LineShort, AlongDirection.Both);
                continue;
            }

            if (chainStart || chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.LineShort, chainStart ? AlongDirection.Negative : AlongDirection.Positive);
                continue;
            }

            if (group.Count == 1)
            {
                roles[idx] = new LabelRole(LabelKind.LineShort, AlongDirection.Both, LoneToward(labels, order, pos, chain));
                continue;
            }

            AlongDirection toward = group.HalfOf(pos);
            if (toward == AlongDirection.None)
            {
                toward = OddMiddleToward(labels, order, pos, chain, group);
            }

            roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, toward);
        }
    }

    // К более длинному соседу; при равных — от центра цепочки.
    private static AlongDirection LoneToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain)
    {
        double before = labels[order[pos - 1]].Length;
        double after = labels[order[pos + 1]].Length;
        if (Math.Abs(before - after) <= LabelLayoutConfig.GeometryToleranceFt)
        {
            return AwayFromChainCenter(chain, pos);
        }

        return before > after ? AlongDirection.Negative : AlongDirection.Positive;
    }

    // Середина нечётной группы. К соседу с тем же значением, иначе к единственному краю цепочки,
    // иначе к соседу с тем же числом символов, иначе от центра.
    private static AlongDirection OddMiddleToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain, Span group)
    {
        LayoutLabel prev = labels[order[pos - 1]];
        LayoutLabel middle = labels[order[pos]];
        LayoutLabel next = labels[order[pos + 1]];
        AlongDirection toward = TowardTheOnly(SameValue(prev, middle), SameValue(next, middle));
        if (toward != AlongDirection.None)
        {
            return toward;
        }

        bool atChainStart = group.First == chain.First;
        bool atChainEnd = group.Last == chain.Last;
        if (atChainStart != atChainEnd)
        {
            return atChainStart ? AlongDirection.Negative : AlongDirection.Positive;
        }

        toward = TowardTheOnly(SameChars(prev, middle), SameChars(next, middle));
        return toward != AlongDirection.None ? toward : AwayFromChainCenter(chain, pos);
    }

    // Совпал ровно один — к нему.
    private static AlongDirection TowardTheOnly(bool prev, bool next) =>
        prev == next ? AlongDirection.None : prev ? AlongDirection.Negative : AlongDirection.Positive;

    // Ровно в центре — к концу.
    private static AlongDirection AwayFromChainCenter(Span chain, int pos) =>
        chain.HalfOf(pos) == AlongDirection.Negative ? AlongDirection.Negative : AlongDirection.Positive;

    private static bool SameChars(LayoutLabel left, LayoutLabel right) => left.CharCount > 0 && left.CharCount == right.CharCount;

    private static bool SameValue(LayoutLabel left, LayoutLabel right) =>
        SameChars(left, right) && Math.Abs(left.Length - right.Length) <= LabelLayoutConfig.SameValueToleranceFt;

    // Подряд короткие одной группы, одно направление и одно число символов.
    private static void AssignStackColumns(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span group, ref int stackGroup)
    {
        for (int pos = group.First + 1; pos < group.Last; pos++)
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
    }
}
