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

    internal static LabelPinResult PinFreeLongs(IReadOnlyList<LayoutLabel> labels, IReadOnlyList<LabelRole> roles, IReadOnlyList<LabelCandidate> staff, IReadOnlyList<IReadOnlyList<LabelBox>> obstacles, Func<bool>? expired = null)
    {
        var pinned = new bool[labels.Count];
        long obstacleChecks = 0;
        long collisionChecks = 0;
        if (labels.Count == 0)
        {
            return new LabelPinResult(pinned, obstacleChecks, collisionChecks);
        }

        var index = LabelSpatialIndex.ForLabels(labels[0].Height);
        for (int i = 0; i < labels.Count; i++)
        {
            if (expired?.Invoke() == true)
            {
                return new LabelPinResult(pinned, obstacleChecks, collisionChecks);
            }

            index.Add(i, staff[i].Envelope);
        }

        for (int i = 0; i < labels.Count; i++)
        {
            if (expired?.Invoke() == true)
            {
                return new LabelPinResult(pinned, obstacleChecks, collisionChecks);
            }

            if (roles[i].Kind != LabelKind.Fit)
            {
                continue;
            }

            LabelCandidate self = staff[i];
            LabelBox reach = self.Envelope.Expand(LabelLayoutConfig.GeometryToleranceFt);
            bool obstacleClear = !ObstacleHits(self, obstacles[i], expired, ref obstacleChecks);
            if (!obstacleClear)
            {
                continue;
            }

            pinned[i] = index.Visit(reach, id =>
            {
                if (id == i)
                {
                    return true;
                }

                collisionChecks++;
                return !LabelGeometry.Conflicts(self, staff[id]);
            });
        }

        return new LabelPinResult(pinned, obstacleChecks, collisionChecks);
    }

    private static bool ObstacleHits(LabelCandidate staff, IReadOnlyList<LabelBox> obstacles, Func<bool>? expired, ref long checks)
    {
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (expired?.Invoke() == true)
            {
                return true;
            }

            checks++;
            if (LabelGeometry.IntersectsObstacle(staff, obstacles[i]))
            {
                return true;
            }
        }

        return false;
    }
}
