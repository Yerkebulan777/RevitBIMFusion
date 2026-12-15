using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelAnchorPrecisionTests
{
    [Theory]
    [InlineData(-1e-14, false)]
    [InlineData(-1e-14, true)]
    [InlineData(1e-14, false)]
    [InlineData(1e-14, true)]
    public void EqualInteriorShortsKeepTheirReadinessUnderLengthNoise(double noise, bool preserveContinuity)
    {
        double[] lengths = [0.7, 0.7, 0.1, 0.1, 0.7, 0.7];
        double[] positions = [0.35, 1.05, 1.45, 1.55, 1.95, 2.65];
        LayoutLabel[] labels = [.. lengths.Select((length, i) => Label(i, 0, i, length, positions[i], 0)), Label(6, 1, 0, 0.7, 1.5, 0.3)];
        IReadOnlyList<LabelQuad>[] obstacles = [.. labels.Select(static _ => (IReadOnlyList<LabelQuad>)[])];
        LabelLayoutResult expected = LabelBatchLayout.ArrangeLabels(labels, obstacles);
        LayoutLabel[] perturbed = [.. labels];
        perturbed[2] = labels[2] with { Length = labels[2].Length + noise };
        if (preserveContinuity)
        {
            for (int i = 2; i < 6; i++)
            {
                var shift = new LabelPoint(i == 2 ? noise / 2 : noise, 0);
                perturbed[i] = perturbed[i] with { Origin = perturbed[i].Origin + shift, DefaultPosition = perturbed[i].DefaultPosition + shift };
            }
        }

        LabelLayoutResult actual = LabelBatchLayout.ArrangeLabels(perturbed, obstacles);

        Assert.Equal(expected.Traces!.Select(trace => trace.Rank), actual.Traces!.Select(trace => trace.Rank));
        Assert.Equal(expected.UnresolvedCount, actual.UnresolvedCount);
        for (int i = 0; i < labels.Length; i++)
        {
            Assert.Equal(expected.Placements[i] is null, actual.Placements[i] is null);
            if (expected.Placements[i] is { } planned && actual.Placements[i] is { } placed)
            {
                Assert.InRange((planned.Position - placed.Position).Length, 0, 1e-9);
            }
        }
    }

    private static LayoutLabel Label(int id, int chain, int sequence, double length, double x, double y) =>
        new(id, chain, sequence, length, new LabelPoint(x, y), new LabelPoint(x, y), new LabelPoint(1, 0), new LabelPoint(0, 1), 0.411, 0.137, CharCount: 3);
}
