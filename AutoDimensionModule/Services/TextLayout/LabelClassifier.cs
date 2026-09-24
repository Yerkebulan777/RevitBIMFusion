namespace AutoDimensionModule.Services.TextLayout;

// Край цепочки — первый или последний сегмент всей цепочки: короткий ищет место сперва вдоль размерной линии (TerminalShort).
// Группа — подряд идущие короткие между длинными или краями цепочки; край группы — её сегмент со стороны продольного
// направления: ставится в группе первым и задаёт колонку столбика, но вдоль линии не ищет, если он не край цепочки.
internal static class LabelClassifier
{
    private readonly record struct ChainShape(int Count, bool HasFit);

    internal static bool IsFit(LayoutLabel label) => label.Length >= label.Width;

    internal static LabelRole[] Classify(IReadOnlyList<LayoutLabel> labels)
    {
        var roles = new LabelRole[labels.Count];
        var keys = new string[labels.Count];
        var order = new int[labels.Count];
        var shapes = new Dictionary<int, ChainShape>();
        for (int i = 0; i < labels.Count; i++)
        {
            keys[i] = LabelCandidates.TextKey(labels[i]);
            order[i] = i;
            shapes.TryGetValue(labels[i].ChainId, out ChainShape shape);
            shapes[labels[i].ChainId] = new ChainShape(shape.Count + 1, shape.HasFit || IsFit(labels[i]));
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

        int chainFirst = 0;
        bool startGroup = false;
        int stackGroup = 0;
        for (int pos = 0; pos < order.Length; pos++)
        {
            int idx = order[pos];
            LayoutLabel label = labels[idx];
            bool chainStart = pos == 0 || labels[order[pos - 1]].ChainId != label.ChainId;
            bool chainEnd = pos == order.Length - 1 || labels[order[pos + 1]].ChainId != label.ChainId;
            if (chainStart)
            {
                chainFirst = pos;
                startGroup = true;
            }

            if (IsFit(label))
            {
                roles[idx] = new LabelRole(LabelKind.Fit, AlongEscape.None);
                startGroup = false;
                continue;
            }

            // Группа у начала — к началу, вслед за краем цепочки; у конца и в середине — к концу.
            // Цепочка целиком из коротких делится пополам: первая половина — к началу, середина и вторая — к концу.
            ChainShape shape = shapes[label.ChainId];
            int index = pos - chainFirst;
            bool towardStart = shape.HasFit ? startGroup : (2 * index) + 1 < shape.Count;
            AlongEscape toward = towardStart ? AlongEscape.Negative : AlongEscape.Positive;
            if (chainStart && chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
            }
            else if (chainStart || chainEnd)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, toward);
            }
            else
            {
                roles[idx] = new LabelRole(LabelKind.InnerShort, AlongEscape.None, toward);
            }

            // Столбик — подряд короткие одной группы с одним направлением и одинаковым числом символов.
            if (chainStart || label.CharCount < 1)
            {
                continue;
            }

            int prev = order[pos - 1];
            if (IsFit(labels[prev])
                || labels[prev].CharCount != label.CharCount
                || roles[prev].AlongPreference != roles[idx].AlongPreference)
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

        return roles;
    }
}
