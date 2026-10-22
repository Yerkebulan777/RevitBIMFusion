namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelForecast
{
    internal static LabelQuad[] Frames(IReadOnlyList<LabelComponentPlan> plans, IReadOnlyList<LabelCandidate> snapshots) =>
        [.. Candidates(plans, snapshots).Select(static candidate => candidate.Frame)];

    internal static LabelCandidate[] Candidates(IReadOnlyList<LabelComponentPlan> plans, IReadOnlyList<LabelCandidate> snapshots)
    {
        var indices = new Dictionary<string, int>(snapshots.Count, StringComparer.Ordinal);
        LabelCandidate[] candidates = [.. snapshots];
        for (int i = 0; i < snapshots.Count; i++)
        {
            indices.Add(snapshots[i].TextKey, i);
        }

        _ = LabelApply.Run(plans,
            key => indices.TryGetValue(key, out int i) ? snapshots[i] : null,
            (key, candidate) =>
            {
                candidates[indices[key]] = candidate;
                return true;
            });
        return candidates;
    }
}
