namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelClassifier
{
    private readonly record struct Span(int First, int Last)
    {
        internal int Count => Last - First;

        internal bool Contains(int pos) => pos >= First && pos < Last;

        internal AlongDirection GetDirectionFromCenter(int pos)
        {
            int offset = (2 * (pos - First)) + 1 - Count;
            return offset < 0 ? AlongDirection.Negative : offset > 0 ? AlongDirection.Positive : AlongDirection.None;
        }
    }

    internal static bool FitsOnSegment(LayoutLabel label) => label.Length >= label.Width;

    internal static LabelRole[] ClassifyLabels(IReadOnlyList<LayoutLabel> labels)
    {
        var roles = new LabelRole[labels.Count];
        var keys = new string[labels.Count];
        var order = new int[labels.Count];
        for (int i = 0; i < labels.Count; i++)
        {
            keys[i] = LabelCandidates.BuildTextKey(labels[i]);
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
                if (FitsOnSegment(labels[order[groupFirst]]))
                {
                    roles[order[groupFirst]] = new LabelRole(LabelKind.Fit, AlongDirection.None, GetDirectionTowardCenter(new Span(chainFirst, chainLast), groupFirst));
                    continue;
                }

                while (groupLast < chainLast && !FitsOnSegment(labels[order[groupLast]]))
                {
                    groupLast++;
                }

                var group = new Span(groupFirst, groupLast);
                var chain = new Span(chainFirst, chainLast);
                ClassifyShortLabelGroup(labels, order, roles, chain, group);
                AssignStackColumns(labels, order, roles, group, ref stackGroup);
                MarkEdgeColumns(labels, order, roles, chain, group);
            }
        }

        return roles;
    }

    private static void ClassifyShortLabelGroup(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span chain, Span group)
    {
        AlongDirection edge = GetSingleChainEdge(chain, group);
        Span edgeColumn = FindEdgeColumn(labels, order, group, edge);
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
                if (LabelLayoutConfig.IsLineNeighbor(Math.Max(before, after)))
                {
                    AlongDirection toward = before == after ? GetLoneDirection(chain, pos)
                        : before > after ? AlongDirection.Negative : AlongDirection.Positive;
                    AlongDirection preferred = ChoosePlacementDirection(labels, order, pos, chain, group, edge, edgeColumn);
                    roles[idx] = new LabelRole(LabelKind.LineShort, AlongDirection.Both, preferred) { LineDirections = toward };
                }
                else
                {
                    roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, ChoosePlacementDirection(labels, order, pos, chain, group, edge, edgeColumn));
                }
            }
            else if (pos == group.First || pos == group.Last - 1)
            {
                AlongDirection outward = pos == group.First ? AlongDirection.Negative : AlongDirection.Positive;
                int neighbor = order[pos == group.First ? pos - 1 : pos + 1];
                roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, outward)
                {
                    LineDirections = LabelLayoutConfig.IsLineNeighbor(labels[neighbor].Length) ? outward : AlongDirection.None,
                    LineNeighborIndex = neighbor,
                    GroupEdge = true,
                };
            }
            else
            {
                bool ignoresRoom = edgeOutsideRoom && edgeColumn.Contains(pos) && labels[idx].HasRoomAlong;
                roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, ChoosePlacementDirection(labels, order, pos, chain, group, edge, edgeColumn))
                {
                    IgnoresRoom = ignoresRoom,
                    DirectionOverRoom = !ignoresRoom && labels[idx].StaysInRoom is { } stays && stays != LayoutLabel.AnyPoint,
                };
            }
        }

        if (group.Count == 2)
        {
            int first = order[group.First];
            int second = order[group.First + 1];
            roles[first] = roles[first] with { GroupPartnerIndex = second };
            roles[second] = roles[second] with { GroupPartnerIndex = first };
        }
    }

    private static AlongDirection ChoosePlacementDirection(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain, Span group, AlongDirection edge, Span edgeColumn)
    {
        if (edgeColumn.Contains(pos))
        {
            return edge;
        }

        if (group.Count >= 2)
        {
            AlongDirection half = group.GetDirectionFromCenter(pos);
            return half != AlongDirection.None ? half : ChooseMiddleLabelDirection(labels, order, pos, chain, edge);
        }

        // Lone short: toward the longer neighbour, equal neighbours toward the line centre; the room does not decide the side.
        return ChooseIsolatedLabelDirection(labels, order, pos, chain);
    }

    private static AlongDirection GetSingleChainEdge(Span chain, Span group)
    {
        bool atStart = group.First == chain.First;
        bool atEnd = group.Last == chain.Last;
        return atStart == atEnd ? AlongDirection.None : atStart ? AlongDirection.Negative : AlongDirection.Positive;
    }

    private static Span FindEdgeColumn(IReadOnlyList<LayoutLabel> labels, int[] order, Span group, AlongDirection edge)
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
            && HaveSameCharacterCount(labels[order[pos - step]], labels[order[pos]])
            && CanStackLabels(labels[order[pos - step]], labels[order[pos]]))
        {
            pos += step;
        }

        return step > 0 ? new Span(edgePos + 1, pos) : new Span(pos + 1, edgePos);
    }

    private static AlongDirection ChooseIsolatedLabelDirection(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain)
    {
        double before = labels[order[pos - 1]].Length;
        double after = labels[order[pos + 1]].Length;
        if (Math.Abs(before - after) <= LabelLayoutConfig.GeometryTolerance)
        {
            return GetLoneDirection(chain, pos);
        }

        return before > after ? AlongDirection.Negative : AlongDirection.Positive;
    }

    private static AlongDirection ChooseMiddleLabelDirection(IReadOnlyList<LayoutLabel> labels, int[] order, int pos, Span chain, AlongDirection edge)
    {
        LayoutLabel prev = labels[order[pos - 1]];
        LayoutLabel middle = labels[order[pos]];
        LayoutLabel next = labels[order[pos + 1]];
        AlongDirection toward = ChooseOnlyAvailableDirection(HaveSameValue(prev, middle), HaveSameValue(next, middle));
        if (toward != AlongDirection.None)
        {
            return toward;
        }

        if (edge != AlongDirection.None)
        {
            return edge;
        }

        toward = ChooseOnlyAvailableDirection(HaveSameCharacterCount(prev, middle), HaveSameCharacterCount(next, middle));
        return toward != AlongDirection.None ? toward : GetDirectionAwayFromCenter(chain, pos);
    }

    private static AlongDirection ChooseOnlyAvailableDirection(bool prev, bool next) =>
        prev == next ? AlongDirection.None : prev ? AlongDirection.Negative : AlongDirection.Positive;

    private static AlongDirection GetDirectionAwayFromCenter(Span chain, int pos) =>
        chain.GetDirectionFromCenter(pos) == AlongDirection.Negative ? AlongDirection.Negative : AlongDirection.Positive;

    // Row members start away from the row centre; every other label starts toward the line centre (exact centre: positive).
    private static AlongDirection GetLoneDirection(Span chain, int pos)
    {
        AlongDirection toward = GetDirectionTowardCenter(chain, pos);
        return toward != AlongDirection.None ? toward : AlongDirection.Positive;
    }

    private static AlongDirection GetDirectionTowardCenter(Span chain, int pos) =>
        chain.GetDirectionFromCenter(pos) switch
        {
            AlongDirection.Negative => AlongDirection.Positive,
            AlongDirection.Positive => AlongDirection.Negative,
            _ => AlongDirection.None,
        };

    private static bool HaveSameCharacterCount(LayoutLabel left, LayoutLabel right) => left.CharCount > 0 && left.CharCount == right.CharCount;

    private static bool HaveSameValue(LayoutLabel left, LayoutLabel right) =>
        HaveSameCharacterCount(left, right) && Math.Abs(left.Length - right.Length) <= LabelLayoutConfig.SameValueTolerance;

    private static bool CanStackLabels(LayoutLabel near, LayoutLabel label) =>
        near.CharCount > 0 && label.CharCount > 0
        && (label.CharCount >= LabelLayoutConfig.DenseCharCount
            || Math.Abs((label.Origin - near.Origin).Dot(label.Along)) <= LabelLayoutConfig.DenseSpacingWidthFactor * label.Width);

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

    private static void AssignStackColumns(IReadOnlyList<LayoutLabel> labels, int[] order, LabelRole[] roles, Span group, ref int stackGroup)
    {
        int height = 1;
        for (int pos = group.First + 1; pos < group.Last; pos++)
        {
            int prev = order[pos - 1];
            int idx = order[pos];
            if (!CanStackLabels(labels[prev], labels[idx])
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
