namespace AutoDimensionModule.Services.TextLayout;

// Край цепочки — первый или последний сегмент всей цепочки: короткий ищет место сперва вдоль размерной линии (TerminalShort).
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
        internal AlongEscape HalfOf(int pos)
        {
            int offset = (2 * (pos - First)) + 1 - Count;
            return offset < 0 ? AlongEscape.Negative : offset > 0 ? AlongEscape.Positive : AlongEscape.None;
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
                    roles[order[groupFirst]] = new LabelRole(LabelKind.Fit, AlongEscape.None);
                    continue;
                }

                while (groupLast < chainLast && !IsFit(labels[order[groupLast]]))
                {
                    groupLast++;
                }

                var group = new Span(groupFirst, groupLast);
                ClassifyGroup(labels, order, roles, new Span(chainFirst, chainLast), group);
                StackGroup(labels, order, roles, group, ref stackGroup);
            }
        }

        return roles;
    }

    // Группа расходится от своего центра: первая половина — к началу, вторая — к концу. Край цепочки — всегда наружу.
    // Средний нечётной группы идёт к соседу с тем же числом символов (встаёт с ним столбиком), иначе — от центра цепочки.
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
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
                continue;
            }

            if (chainStart || chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, chainStart ? AlongEscape.Negative : AlongEscape.Positive);
                continue;
            }

            if (group.Count == 1)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both, LoneToward(labels, order, pos, chain));
                continue;
            }

            AlongEscape toward = group.HalfOf(pos);
            if (toward == AlongEscape.None)
            {
                toward = MiddleToward(labels, order, pos, chain);
            }

            roles[idx] = new LabelRole(LabelKind.InnerShort, AlongEscape.None, toward);
        }
    }

    // Соседи одиночного — длинные сегменты: к более длинному, при равных — от центра цепочки.
    private static AlongEscape LoneToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain)
    {
        double before = labels[order[pos - 1]].Length;
        double after = labels[order[pos + 1]].Length;
        if (Math.Abs(before - after) <= LabelLayoutConfig.GeometryToleranceFt)
        {
            return AwayFromChainCenter(chain, pos);
        }

        return before > after ? AlongEscape.Negative : AlongEscape.Positive;
    }

    // Средний нечётной группы (от трёх): оба соседа — в той же группе.
    private static AlongEscape MiddleToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain)
    {
        bool prevSame = SameChars(labels[order[pos - 1]], labels[order[pos]]);
        bool nextSame = SameChars(labels[order[pos + 1]], labels[order[pos]]);
        if (prevSame != nextSame)
        {
            return prevSame ? AlongEscape.Negative : AlongEscape.Positive;
        }

        return AwayFromChainCenter(chain, pos);
    }

    // Ровно в центре цепочки — к концу.
    private static AlongEscape AwayFromChainCenter(Span chain, int pos) =>
        chain.HalfOf(pos) == AlongEscape.Negative ? AlongEscape.Negative : AlongEscape.Positive;

    private static bool SameChars(LayoutLabel left, LayoutLabel right) => left.CharCount > 0 && left.CharCount == right.CharCount;

    // Столбик — подряд короткие одной группы с одним направлением и одинаковым числом символов.
    private static void StackGroup(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span group, ref int stackGroup)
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
