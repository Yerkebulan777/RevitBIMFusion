using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

internal static class LabelLayoutTestKit
{
    // Бесконечные оси препятствий.
    internal static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels)
    {
        IReadOnlyList<LabelQuad> empty = [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(empty, labels.Count).ToArray());
    }

    internal static LayoutLabel Fit(int id, double x, double length = 10) =>
        new(id, id, 0, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: $"f{id}");

    internal static LayoutLabel Short(int id, double x, int sequence) =>
        new(id, 0, sequence, 0.7, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "s");

    internal static Dictionary<string, string> Keys(LabelLayoutResult result) =>
        result.Placements.Where(candidate => candidate is not null).ToDictionary(candidate => candidate!.TextKey, candidate => candidate!.CandidateKey, StringComparer.Ordinal);

    internal static void AssertClear(LabelLayoutResult result)
    {
        for (int i = 0; i < result.Placements.Length; i++)
        {
            for (int j = 0; j < i; j++)
            {
                Assert.False(LabelGeometry.Conflicts(result.Placements[i]!, result.Placements[j]!));
            }
        }
    }
}
