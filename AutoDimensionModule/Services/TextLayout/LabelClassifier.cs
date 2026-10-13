namespace AutoDimensionModule.Services.TextLayout;

// Роль, направление вдоль и столбик каждого короткого. Правила — Docs/AutoDimension-TextLayout.md, «Кто куда ищет».
internal static class LabelClassifier
{
    // [First, Last).
    private readonly record struct Span(int First, int Last)
    {
        internal int Count => Last - First;

        internal bool Contains(int pos) => pos >= First && pos < Last;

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
                var chain = new Span(chainFirst, chainLast);
                ClassifyGroup(labels, order, roles, chain, group);
                AssignStackColumns(labels, order, roles, group, ref stackGroup);
                MarkEdgeColumns(labels, order, roles, chain, group);
            }
        }

        return roles;
    }

    private static void ClassifyGroup(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span chain, Span group)
    {
        // Край цепочки и его колонка п.3 — наружу. Край вне помещения (RoomAlong) и соседи колонки,
        // тоже вне помещения, помещением не держатся: край — на линии, колонка — над ним.
        AlongDirection edge = SoleChainEdge(chain, group);
        Span edgeColumn = EdgeColumn(labels, order, group, edge);
        bool edgeOutsideRoom = edge != AlongDirection.None
            && labels[order[edge == AlongDirection.Negative ? group.First : group.Last - 1]].HasRoomAlong;
        for (int pos = group.First; pos < group.Last; pos++)
        {
            int idx = order[pos];
            bool chainStart = pos == chain.First;
            bool chainEnd = pos == chain.Last - 1;
            if (chainStart && chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.LineShort, AlongDirection.Both, labels[idx].RoomAlong);
            }
            else if (chainStart || chainEnd)
            {
                AlongDirection outward = chainStart ? AlongDirection.Negative : AlongDirection.Positive;
                roles[idx] = new LabelRole(LabelKind.LineShort, outward) { IgnoresRoom = labels[idx].HasRoomAlong };
            }
            else if (group.Count == 1)
            {
                double before = labels[order[pos - 1]].Length;
                double after = labels[order[pos + 1]].Length;
                if (Math.Max(before, after) >= LabelLayoutConfig.MinLineNeighborLength)
                {
                    AlongDirection toward = before == after ? AwayFromChainCenter(chain, pos)
                        : before > after ? AlongDirection.Negative : AlongDirection.Positive;
                    AlongDirection preferred = Toward(labels, order, pos, chain, group, edge, edgeColumn);
                    roles[idx] = new LabelRole(LabelKind.LineShort, AlongDirection.Both, preferred) { LineDirections = toward };
                }
                else
                {
                    roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, Toward(labels, order, pos, chain, group, edge, edgeColumn));
                }
            }
            else if (pos == group.First || pos == group.Last - 1)
            {
                AlongDirection outward = pos == group.First ? AlongDirection.Negative : AlongDirection.Positive;
                int neighbor = order[pos == group.First ? pos - 1 : pos + 1];
                roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, outward)
                {
                    LineDirections = labels[neighbor].Length >= LabelLayoutConfig.MinLineNeighborLength ? outward : AlongDirection.None,
                    LineNeighborIndex = neighbor,
                    GroupEdge = true,
                };
            }
            else
            {
                bool ignoresRoom = edgeOutsideRoom && edgeColumn.Contains(pos) && labels[idx].HasRoomAlong;
                roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, Toward(labels, order, pos, chain, group, edge, edgeColumn))
                {
                    IgnoresRoom = ignoresRoom,
                    // Половины группы идут к своим концам: помещение не разворачивает одну половину на другую (иначе «50 50» рядом на одной стороне).
                    DirectionOverRoom = !ignoresRoom && labels[idx].StaysInRoom is { } stays && stays != LayoutLabel.AnyPoint,
                };
            }
        }

        // Пара: каждый знает второго, в том числе край цепочки (LineShort).
        if (group.Count == 2)
        {
            int first = order[group.First];
            int second = order[group.First + 1];
            roles[first] = roles[first] with { GroupPartnerIndex = second };
            roles[second] = roles[second] with { GroupPartnerIndex = first };
        }
    }

    // Направление внутреннего короткого — первое подошедшее правило таблицы «Кто куда ищет».
    private static AlongDirection Toward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain, Span group, AlongDirection edge, Span edgeColumn)
    {
        // Плотные от края — к краю и вне помещения (иначе половины рвут столбик).
        if (edgeColumn.Contains(pos))
        {
            return edge;
        }

        // Группа ≥ 2: половины к концам (к соседним длинным), в том числе вне помещения —
        // иначе Roomless → AwayFromChainCenter даёт обоим один знак (к ближнему концу цепочки),
        // и крайние уезжают от длинного к центру ряда (ShortGroupEndsNextToLongShiftTowardThatLong).
        if (group.Count >= 2)
        {
            AlongDirection half = group.HalfOf(pos);
            return half != AlongDirection.None ? half : OddMiddleToward(labels, order, pos, chain, edge);
        }

        if (labels[order[pos]].HasRoomAlong)
        {
            return labels[order[pos]].RoomAlong;
        }

        if (labels[order[pos]].Roomless)
        {
            return AwayFromChainCenter(chain, pos);
        }

        return LoneToward(labels, order, pos, chain);
    }

    // Группа касается ровно одного края цепочки — к нему; иначе None.
    private static AlongDirection SoleChainEdge(Span chain, Span group)
    {
        bool atStart = group.First == chain.First;
        bool atEnd = group.Last == chain.Last;
        return atStart == atEnd ? AlongDirection.None : atStart ? AlongDirection.Negative : AlongDirection.Positive;
    }

    // От края внутрь, не захватывая край группы у длинного соседа.
    private static Span EdgeColumn(IReadOnlyList<LayoutLabel> labels, int[] order, Span group, AlongDirection edge)
    {
        if (edge == AlongDirection.None)
        {
            return default;
        }

        int step = edge == AlongDirection.Negative ? 1 : -1;
        int edgePos = step > 0 ? group.First : group.Last - 1;
        int pos = edgePos + step;
        while (group.Contains(pos)
            && pos != (step > 0 ? group.Last - 1 : group.First)
            && Math.Abs(pos - edgePos) <= LabelLayoutConfig.MaxRows
            && Stackable(labels[order[pos - step]], labels[order[pos]]))
        {
            pos += step;
        }

        return step > 0 ? new Span(edgePos + 1, pos) : new Span(pos + 1, edgePos);
    }

    // К более длинному соседу; при равных — от центра цепочки.
    private static AlongDirection LoneToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain)
    {
        double before = labels[order[pos - 1]].Length;
        double after = labels[order[pos + 1]].Length;
        if (Math.Abs(before - after) <= LabelLayoutConfig.GeometryTolerance)
        {
            return AwayFromChainCenter(chain, pos);
        }

        return before > after ? AlongDirection.Negative : AlongDirection.Positive;
    }

    // Середина нечётной группы. К соседу с тем же значением, иначе к единственному краю цепочки,
    // иначе к соседу с тем же числом символов, иначе от центра цепочки.
    private static AlongDirection OddMiddleToward(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain, AlongDirection edge)
    {
        LayoutLabel prev = labels[order[pos - 1]];
        LayoutLabel middle = labels[order[pos]];
        LayoutLabel next = labels[order[pos + 1]];
        AlongDirection toward = TowardTheOnly(SameValue(prev, middle), SameValue(next, middle));
        if (toward != AlongDirection.None)
        {
            return toward;
        }

        if (edge != AlongDirection.None)
        {
            return edge;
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
        SameChars(left, right) && Math.Abs(left.Length - right.Length) <= LabelLayoutConfig.SameValueTolerance;

    // Плотные соседи: одно число символов и (CharCount ≥ DenseCharCount / центры не дальше доли ширины рамки).
    private static bool Stackable(LayoutLabel near, LayoutLabel label) =>
        SameChars(near, label)
        && (label.CharCount >= LabelLayoutConfig.DenseCharCount
            || Math.Abs((label.Origin - near.Origin).Dot(label.Along)) <= LabelLayoutConfig.DenseSpacingWidthFactor * label.Width);

    // Остальные RowShort столбика, в который входит край цепочки, идут к краю раньше помещения.
    // Только если помещение учитывается: без него (AnyPoint, null) и при IgnoresRoom ключ ничего не решает.
    private static void MarkEdgeColumns(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span chain, Span group)
    {
        int first = group.Contains(chain.First) ? roles[order[chain.First]].StackGroupId : 0;
        int last = group.Contains(chain.Last - 1) ? roles[order[chain.Last - 1]].StackGroupId : 0;
        for (int pos = group.First; pos < group.Last; pos++)
        {
            int idx = order[pos];
            int id = roles[idx].StackGroupId;
            if (roles[idx].Kind == LabelKind.RowShort && !roles[idx].IgnoresRoom && id != 0 && (id == first || id == last)
                && labels[idx].StaysInRoom is { } stays && stays != LayoutLabel.AnyPoint)
            {
                roles[idx] = roles[idx] with { DirectionFirst = true };
            }
        }
    }

    // Подряд плотные соседи одной группы с одним направлением; в столбике не больше MaxRows + 1 (ряды 0…MaxRows).
    private static void AssignStackColumns(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span group, ref int stackGroup)
    {
        int height = 1;
        for (int pos = group.First + 1; pos < group.Last; pos++)
        {
            int prev = order[pos - 1];
            int idx = order[pos];
            if (!Stackable(labels[prev], labels[idx])
                || roles[prev].AlongPreference != roles[idx].AlongPreference
                || height > LabelLayoutConfig.MaxRows)
            {
                height = 1;
                continue;
            }

            if (roles[prev].StackGroupId == 0)
            {
                stackGroup++;
                roles[prev] = roles[prev] with { StackGroupId = stackGroup };
            }

            roles[idx] = roles[idx] with { StackGroupId = roles[prev].StackGroupId };
            height++;
        }
    }
}
