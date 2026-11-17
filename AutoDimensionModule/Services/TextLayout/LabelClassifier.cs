namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelClassifier
{
    private readonly record struct ChainOrder(IReadOnlyList<LayoutLabel> Labels, int[] Order, LabelRole[] Roles);

    private readonly record struct Span(int First, int Last)
    {
        internal int Count => Last - First;

        internal AlongDirection GetDirectionFromCenter(int pos)
        {
            int offset = (2 * (pos - First)) + 1 - Count;
            return offset < 0 ? AlongDirection.Negative : offset > 0 ? AlongDirection.Positive : AlongDirection.None;
        }
    }

    internal static bool FitsOnSegment(LayoutLabel label) => label.Length >= label.Width;

    internal static bool IsLongFit(LayoutLabel label) => FitsOnSegment(label) && LabelLayoutConfig.IsLineNeighbor(label.Length);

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

            var chain = new Span(chainFirst, chainLast);
            for (int pos = chainFirst; pos < chainLast;)
            {
                int idx = order[pos];
                if (FitsOnSegment(labels[idx]))
                {
                    roles[idx] = ClassifyFit(labels, order, chain, pos);
                    pos++;
                    continue;
                }

                if (pos == chainFirst || pos == chainLast - 1)
                {
                    roles[idx] = ClassifyEdgeShort(labels, order, chain, pos);
                    pos++;
                    continue;
                }

                if (!IsInteriorShort(labels, order, chain, pos - 1) && !IsInteriorShort(labels, order, chain, pos + 1))
                {
                    roles[idx] = ClassifyIsolatedShort(labels, order, chain, pos);
                    pos++;
                    continue;
                }

                int groupEnd = pos + 1;
                while (groupEnd < chainLast && IsInteriorShort(labels, order, chain, groupEnd))
                {
                    groupEnd++;
                }

                var group = new Span(pos, groupEnd);
                ClassifyRowShortGroup(new ChainOrder(labels, order, roles), chain, group, ref stackGroup);
                pos = groupEnd;
            }

            if (chain.Count == 2 && !FitsOnSegment(labels[order[chainFirst]]) && !FitsOnSegment(labels[order[chainLast - 1]]))
            {
                int first = order[chainFirst], second = order[chainLast - 1];
                roles[first] = roles[first] with { GroupPartnerIndex = second };
                roles[second] = roles[second] with { GroupPartnerIndex = first };
            }
        }

        return roles;
    }

    private static LabelRole ClassifyFit(IReadOnlyList<LayoutLabel> labels, int[] order, Span chain, int pos)
    {
        int idx = order[pos];
        LabelKind kind = LabelLayoutConfig.IsLineNeighbor(labels[idx].Length) ? LabelKind.FitLong : LabelKind.FitMedium;
        (AlongDirection lineDirs, int negNeighbor, int posNeighbor) = FindLongFitNeighbors(labels, order, chain, pos);
        return new LabelRole(kind, AlongDirection.None, GetDirectionTowardCenter(chain, pos))
        {
            LineDirections = lineDirs,
            NegativeLineNeighborIndex = negNeighbor,
            PositiveLineNeighborIndex = posNeighbor,
        };
    }

    private static LabelRole ClassifyEdgeShort(IReadOnlyList<LayoutLabel> labels, int[] order, Span chain, int pos)
    {
        if (chain.Count == 1)
        {
            return new LabelRole(LabelKind.EdgeShort, AlongDirection.Both, AlongDirection.Negative)
            {
                LineDirections = AlongDirection.None,
            };
        }

        AlongDirection outward = pos == chain.First ? AlongDirection.Negative : AlongDirection.Positive;
        AlongDirection inward = Reverse(outward);
        int neighborIdx = order[pos == chain.First ? pos + 1 : pos - 1];
        bool neighborLongFit = IsLongFit(labels[neighborIdx]);
        return new LabelRole(LabelKind.EdgeShort, outward, outward)
        {
            LineDirections = neighborLongFit ? inward : AlongDirection.None,
            NegativeLineNeighborIndex = neighborLongFit && outward == AlongDirection.Positive ? neighborIdx : -1,
            PositiveLineNeighborIndex = neighborLongFit && outward == AlongDirection.Negative ? neighborIdx : -1,
        };
    }

    private static LabelRole ClassifyIsolatedShort(IReadOnlyList<LayoutLabel> labels, int[] order, Span chain, int pos)
    {
        (AlongDirection lineDirs, int negNeighbor, int posNeighbor) = FindLongFitNeighbors(labels, order, chain, pos);
        return new LabelRole(LabelKind.IsolatedShort, AlongDirection.None, GetDirectionTowardLongerFit(labels, order, chain, pos))
        {
            LineDirections = lineDirs,
            NegativeLineNeighborIndex = negNeighbor,
            PositiveLineNeighborIndex = posNeighbor,
        };
    }

    // Both neighbours fit: go toward the longer one; equal lengths -> toward chain centre.
    private static AlongDirection GetDirectionTowardLongerFit(IReadOnlyList<LayoutLabel> labels, int[] order, Span chain, int pos)
    {
        LayoutLabel prev = labels[order[pos - 1]];
        LayoutLabel next = labels[order[pos + 1]];
        double diff = prev.Length - next.Length;
        if (FitsOnSegment(prev) && FitsOnSegment(next) && Math.Abs(diff) > LabelLayoutConfig.GeometryTolerance)
        {
            return diff > 0 ? AlongDirection.Negative : AlongDirection.Positive;
        }

        return GetDirectionTowardCenter(chain, pos);
    }

    private static void ClassifyRowShortGroup(ChainOrder ctx, Span chain, Span group, ref int stackGroup)
    {
        AlongDirection touchedEdge = GetTouchedChainEdge(chain, group);
        for (int pos = group.First; pos < group.Last; pos++)
        {
            int idx = ctx.Order[pos];
            AlongDirection half = group.GetDirectionFromCenter(pos);
            AlongDirection preferred = half != AlongDirection.None
                ? half
                : ChooseMiddleLabelDirection(ctx.Labels, ctx.Order, pos, chain, touchedEdge);
            (AlongDirection lineDirs, int negNeighbor, int posNeighbor) = FindLongFitNeighbors(ctx.Labels, ctx.Order, chain, pos);
            ctx.Roles[idx] = new LabelRole(LabelKind.RowShort, AlongDirection.None, preferred)
            {
                LineDirections = lineDirs,
                NegativeLineNeighborIndex = negNeighbor,
                PositiveLineNeighborIndex = posNeighbor,
            };
        }

        if (group.Count == 2)
        {
            int first = ctx.Order[group.First], second = ctx.Order[group.First + 1];
            ctx.Roles[first] = ctx.Roles[first] with { GroupPartnerIndex = second };
            ctx.Roles[second] = ctx.Roles[second] with { GroupPartnerIndex = first };
        }

        AssignStackGroups(ctx.Order, ctx.Roles, group, ref stackGroup);
    }

    private static (AlongDirection Directions, int NegativeNeighbor, int PositiveNeighbor) FindLongFitNeighbors(IReadOnlyList<LayoutLabel> labels, int[] order, Span chain, int pos)
    {
        int negNeighbor = pos > chain.First && IsLongFit(labels[order[pos - 1]]) ? order[pos - 1] : -1;
        int posNeighbor = pos + 1 < chain.Last && IsLongFit(labels[order[pos + 1]]) ? order[pos + 1] : -1;
        AlongDirection dirs = (negNeighbor >= 0 ? AlongDirection.Negative : AlongDirection.None)
            | (posNeighbor >= 0 ? AlongDirection.Positive : AlongDirection.None);
        return (dirs, negNeighbor, posNeighbor);
    }

    private static bool IsInteriorShort(IReadOnlyList<LayoutLabel> labels, int[] order, Span chain, int pos) =>
        pos > chain.First && pos < chain.Last - 1 && !FitsOnSegment(labels[order[pos]]);

    private static AlongDirection GetTouchedChainEdge(Span chain, Span group)
    {
        bool atStart = group.First == chain.First + 1;
        bool atEnd = group.Last == chain.Last - 1;
        return atStart == atEnd ? AlongDirection.None : atStart ? AlongDirection.Negative : AlongDirection.Positive;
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

    private static AlongDirection GetDirectionTowardCenter(Span chain, int pos) =>
        chain.GetDirectionFromCenter(pos) == AlongDirection.Positive ? AlongDirection.Negative : AlongDirection.Positive;

    private static AlongDirection Reverse(AlongDirection direction) => direction switch
    {
        AlongDirection.Positive => AlongDirection.Negative,
        AlongDirection.Negative => AlongDirection.Positive,
        _ => AlongDirection.None,
    };

    private static bool HaveSameCharacterCount(LayoutLabel left, LayoutLabel right) => left.CharCount > 0 && left.CharCount == right.CharCount;

    private static bool HaveSameValue(LayoutLabel left, LayoutLabel right) =>
        HaveSameCharacterCount(left, right) && Math.Abs(left.Length - right.Length) <= LabelLayoutConfig.SameValueTolerance;

    private static void AssignStackGroups(int[] order, LabelRole[] roles, Span group, ref int stackGroup)
    {
        int height = 1;
        for (int pos = group.First + 1; pos < group.Last; pos++)
        {
            int prev = order[pos - 1];
            int idx = order[pos];
            if (roles[prev].AlongPreference != roles[idx].AlongPreference || height > LabelLayoutConfig.MaxRows)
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
