namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelForecast
{
    internal static LabelQuad[] Frames(IReadOnlyList<LabelComponentPlan> plans, IReadOnlyList<LabelCandidate> snapshots)
    {
        var indices = new Dictionary<string, int>(snapshots.Count, StringComparer.Ordinal);
        var frames = new LabelQuad[snapshots.Count];
        for (int i = 0; i < snapshots.Count; i++)
        {
            indices.Add(snapshots[i].TextKey, i);
            frames[i] = snapshots[i].Frame;
        }

        // Те же правила целой компоненты, выноски и допуска записи; вместо Revit меняется только прогноз.
        _ = LabelApply.Run(plans,
            key => indices.TryGetValue(key, out int i) ? snapshots[i] : null,
            (key, candidate) =>
            {
                frames[indices[key]] = candidate.Frame;
                return true;
            });
        return frames;
    }
}
