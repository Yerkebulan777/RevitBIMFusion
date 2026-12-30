using AutoDimensionModule.Lines;

namespace AutoDimensionModule.TextLayout;

/// <summary>Подтягивание далёких подписей: поиск берёт первое место с крупным шагом и пропускает узкие просветы рядом.</summary>
internal static partial class LabelBatchLayout
{
    // Подписи без места не трогаются: по ним отсекаются планы (CountPermanent).
    private static void PullFarLabelsCloser(Batch batch, PlanXyIndex placed)
    {
        bool moved = true;
        while (moved)
        {
            moved = false;
            int[] far = [.. Enumerable.Range(0, batch.Labels.Count)
                .Where(i => batch.Placements[i] is { Row: >= LabelLayoutConfig.FarRow })
                .OrderByDescending(i => (batch.Placements[i]!.Position - batch.Labels[i].DefaultPosition).Length)
                .ThenBy(i => batch.Traces[i].Rank)];
            foreach (int i in far)
            {
                moved |= TryPullCloser(batch, i, placed);
            }
        }
    }

    private static bool TryPullCloser(Batch batch, int i, PlanXyIndex placed)
    {
        LabelCandidate current = batch.Placements[i]!;
        foreach (LabelCandidate closer in LabelCandidates.EnumerateCloser(batch.Labels[i], current))
        {
            // Мимо IsObstacleClear: его кеш ищет по ссылке, а эти кандидаты одноразовые и только занимали бы память.
            if (IsClearOfBoxes(batch, i, closer) && IsDimensionLineClear(batch, i, closer, out _)
                && FindPlacedBlocker(batch, closer, placed, ignored: i) < 0)
            {
                placed.Remove(i);
                placed.Add(i, closer.Envelope);
                batch.Placements[i] = closer;
                return true;
            }
        }

        return false;
    }
}
