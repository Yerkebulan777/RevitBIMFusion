namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelClassifier
{
    internal static bool IsFit(LayoutLabel label) => label.Length >= label.Width + label.FitClearance;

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
            bool prevFit = atStart || IsFit(labels[order[pos - 1]]);
            bool nextFit = atEnd || IsFit(labels[order[pos + 1]]);
            if (atStart && atEnd)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
            }
            else if (atStart || (prevFit && !nextFit))
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Negative);
            }
            else if (atEnd || (!prevFit && nextFit))
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Positive);
            }
            else if (prevFit)
            {
                roles[idx] = new LabelRole(LabelKind.TerminalShort, AlongEscape.Both);
            }
            else
            {
                roles[idx] = new LabelRole(LabelKind.InnerShort, AlongEscape.None);
            }
        }

        return roles;
    }

    internal static bool[] PinFreeLongs(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<LabelRole> roles, IReadOnlyList<LabelCandidate> staff, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles)
    {
        var pinned = new bool[labels.Count];
        var envelopes = new LabelBox[labels.Count];
        for (int i = 0; i < labels.Count; i++)
        {
            envelopes[i] = staff[i].Envelope;
        }

        for (int i = 0; i < labels.Count; i++)
        {
            if (roles[i].Kind != LabelKind.Fit)
            {
                continue;
            }

            LabelCandidate self = staff[i];
            LabelBox reach = envelopes[i].Expand(LabelLayoutConfig.GeometryToleranceFt);
            bool blocked = ObstacleHits(self, obstacles[i]);
            for (int j = 0; j < labels.Count && !blocked; j++)
            {
                blocked = j != i && reach.Intersects(envelopes[j]) && LabelGeometry.Conflicts(self, staff[j]);
            }

            pinned[i] = !blocked;
        }

        return pinned;
    }

    private static bool ObstacleHits(LabelCandidate staff, IReadOnlyList<LabelBox> obstacles)
    {
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (LabelGeometry.IntersectsObstacle(staff, obstacles[i]))
            {
                return true;
            }
        }

        return false;
    }
}
