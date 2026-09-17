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

        for (int pos = 0; pos < order.Length; pos++)
        {
            int idx = order[pos];
            if (IsFit(labels[idx]))
            {
                roles[idx] = new LabelRole(LabelKind.Fit, AlongEscape.None);
                continue;
            }

            bool atStart = pos == 0 || labels[order[pos - 1]].ChainId != labels[idx].ChainId;
            bool atEnd = pos == order.Length - 1 || labels[order[pos + 1]].ChainId != labels[idx].ChainId;
            AlongEscape escape = AlongEscape.None;
            if (atStart)
            {
                escape |= AlongEscape.Negative;
            }

            if (atEnd)
            {
                escape |= AlongEscape.Positive;
            }

            roles[idx] = escape == AlongEscape.None
                ? new LabelRole(LabelKind.InnerShort, AlongEscape.None)
                : new LabelRole(LabelKind.TerminalShort, escape);
        }

        return roles;
    }
}
