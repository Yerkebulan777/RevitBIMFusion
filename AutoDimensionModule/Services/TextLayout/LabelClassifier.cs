namespace AutoDimensionModule.Services.TextLayout;

// Край цепочки — первый или последний сегмент всей цепочки: короткий ищет место сперва вдоль размерной линии (LineShort).
// Группа — подряд идущие короткие между длинными или краями цепочки; она расходится от своего центра в обе стороны.
// Край половины — её сегмент со стороны направления: ставится первым и задаёт колонку столбика, но вдоль линии не ищет,
// если он не край цепочки. Одиночный короткий между длинными ищет вдоль линии в обе стороны, как край цепочки: ближайший
// свободный сдвиг, при равном — к более длинному соседу (при равных соседях — от центра цепочки).
internal static class LabelClassifier
{
    // Полуинтервал позиций в отсортированном order: [First, Last).
    private readonly record struct Span(int First, int Last)
    {
        internal int Count => Last - First;

        // Сторона от центра: первая половина — к началу, вторая — к концу; ровно в центре — None.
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

    // Группа расходится от своего центра: первая половина — к началу, вторая — к концу. Край цепочки — всегда наружу.
    // Средний нечётной группы — по OddMiddleToward.
    // Одиночный между длинными — вдоль линии в обе стороны, при равном сдвиге — к более длинному соседу.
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

    // Соседи одиночного — длинные сегменты: к более длинному, при равных — от центра цепочки.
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

    // Средний нечётной группы (от трёх): оба соседа — в той же группе. Порядок правил:
    // 1. сосед с тем же значением («175» «175») — к нему, столбиком;
    // 2. группа у одного края цепочки — к этому краю: край стоит на линии, ряд над ним свободен, выноска короче;
    // 3. сосед с тем же числом символов — к нему, столбиком; 4. от центра цепочки.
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

    // Совпал ровно один сосед — к нему; оба или ни один — None.
    private static AlongDirection TowardTheOnly(bool prev, bool next) =>
        prev == next ? AlongDirection.None : prev ? AlongDirection.Negative : AlongDirection.Positive;

    // Ровно в центре цепочки — к концу.
    private static AlongDirection AwayFromChainCenter(Span chain, int pos) =>
        chain.HalfOf(pos) == AlongDirection.Negative ? AlongDirection.Negative : AlongDirection.Positive;

    private static bool SameChars(LayoutLabel left, LayoutLabel right) => left.CharCount > 0 && left.CharCount == right.CharCount;

    private static bool SameValue(LayoutLabel left, LayoutLabel right) =>
        SameChars(left, right) && Math.Abs(left.Length - right.Length) <= LabelLayoutConfig.SameValueToleranceFt;

    // Столбик — подряд короткие одной группы с одним направлением и одинаковым числом символов.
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
