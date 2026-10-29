namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelLayoutReuse
{
    internal static LabelLayoutResult? TryReuse(
        IReadOnlyList<LayoutLabel> planned, IReadOnlyList<IReadOnlyList<LabelQuad>> plannedObstacles, LabelLayoutResult result,
        IReadOnlyList<LayoutLabel> actual, IReadOnlyList<IReadOnlyList<LabelQuad>> actualObstacles)
    {
        if (result.Truncated || planned.Count != actual.Count || planned.Count != result.Placements.Length
            || planned.Count != plannedObstacles.Count || actual.Count != actualObstacles.Count
            || planned.Select(static label => (label.ChainId, label.Sequence)).Distinct().Count() != planned.Count)
        {
            return null;
        }

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        bool geometryChanged = false;
        for (int i = 0; i < planned.Count; i++)
        {
            LayoutLabel before = planned[i], after = actual[i];
            string beforeKey = LabelCandidates.BuildTextKey(before);
            bool sameRoom = before.StaysInRoom == after.StaysInRoom
                || (before.RoomRules is not null && ReferenceEquals(before.RoomRules, after.RoomRules)
                    && Equals(before.HomeRoom, after.HomeRoom) && (before.StaysInRoom is null) == (after.StaysInRoom is null));
            if (!sameRoom || Math.Abs(before.Length - after.Length) > LabelLayoutConfig.GeometryTolerance
                || (before.Origin - after.Origin).Length > LabelLayoutConfig.GeometryTolerance
                || (before.DefaultPosition - after.DefaultPosition).Length > LabelLayoutConfig.GeometryTolerance
                || before with { ChainKey = "", StaysInRoom = null, Length = after.Length, Origin = after.Origin, DefaultPosition = after.DefaultPosition }
                    != after with { ChainKey = "", StaysInRoom = null }
                || !plannedObstacles[i].SequenceEqual(actualObstacles[i]) || keys.ContainsKey(beforeKey))
            {
                return null;
            }

            keys.Add(beforeKey, LabelCandidates.BuildTextKey(after));
            geometryChanged |= before.Length != after.Length || before.Origin != after.Origin || before.DefaultPosition != after.DefaultPosition;
        }

        if (keys.Values.Distinct(StringComparer.Ordinal).Count() != keys.Count)
        {
            return null;
        }

        if (result.Placements.Any(candidate => candidate is not null && !keys.ContainsKey(candidate.TextKey))
            || result.Plans.Any(plan => plan.TextKeys.Any(key => !keys.ContainsKey(key))
                || plan.Chosen.Any(candidate => candidate is not null && !keys.ContainsKey(candidate.TextKey))))
        {
            return null;
        }

        var rebased = new Dictionary<string, LabelCandidate>(StringComparer.Ordinal);
        if (geometryChanged)
        {
            if (result.UnresolvedCount != 0 || result.Placements.Any(static candidate => candidate is null))
            {
                return null;
            }

            LabelRole[] roles = LabelClassifier.ClassifyLabels(planned);
            if (!roles.SequenceEqual(LabelClassifier.ClassifyLabels(actual)))
            {
                return null;
            }

            for (int i = 0; i < planned.Count; i++)
            {
                LabelCandidate candidate = result.Placements[i]!;
                if (candidate.TextKey != LabelCandidates.BuildTextKey(planned[i]))
                {
                    return null;
                }
                LayoutLabel label = roles[i].IgnoresRoom ? actual[i] with { StaysInRoom = LayoutLabel.AnyPoint } : actual[i];
                LabelCandidate adjusted = LabelCandidates.RebaseCandidate(label, candidate, candidate.Position + (actual[i].DefaultPosition - planned[i].DefaultPosition));
                if (adjusted.OutOfRoom != candidate.OutOfRoom || adjusted.HasLeader != candidate.HasLeader
                    || (roles[i].Kind == LabelKind.Fit && adjusted.Row == 0 && adjusted.Step > 0
                        && !LabelCandidates.FitsAlongSegment(label, (adjusted.Position - label.DefaultPosition).Dot(label.Along))))
                {
                    return null;
                }
                rebased.Add(candidate.TextKey, adjusted);
            }

            LabelCandidate[] before = [.. result.Placements.Select(static candidate => candidate!)];
            LabelCandidate[] after = [.. before.Select(candidate => rebased[candidate.TextKey])];
            if (after.Where((candidate, i) => !LabelBatchLayout.HasNeighborGap(actual, roles, after, i, candidate)).Any()
                || LabelGeometry.CountConflicts(before, (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, plannedObstacles[i])) != 0
                || LabelGeometry.CountConflicts(after, (i, candidate) => LabelGeometry.CountObstacleHits(candidate.Frame, actualObstacles[i])) != 0)
            {
                return null;
            }
        }

        LabelCandidate? Remap(LabelCandidate? candidate) => candidate is null ? null
            : geometryChanged ? rebased[candidate.TextKey] : candidate with { TextKey = keys[candidate.TextKey] };

        return result with
        {
            Placements = [.. result.Placements.Select(Remap)],
            Components = [.. result.Plans.Select(plan => plan with
            {
                TextKeys = [.. plan.TextKeys.Select(key => keys[key])],
                Chosen = [.. plan.Chosen.Select(Remap)],
            })],
        };
    }
}
