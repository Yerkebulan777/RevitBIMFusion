using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelCrossingWallTests
{
    [Fact]
    public void WallShortDoesNotEnterNeighborRoomFit()
    {
        LayoutLabel[] chain = Contiguous(0.5, 10, 0.4, 0.4, 10);
        LabelBox wall = CrossingWallOver(chain[2], tall: true);
        LabelLayoutResult result = Run(chain, wall);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Placements[2]!.AlongShift < 0);
        Assert.False(InFitSpan(result.Placements[2]!, chain[3]));
        Assert.True(result.Placements[2]!.Row >= result.Placements[1]!.Row);
    }

    [Fact]
    public void ClusterWithoutWallStillSplitsTowardFits()
    {
        LayoutLabel[] chain = Contiguous(0.5, 10, 0.4, 0.4, 10);
        LabelLayoutResult result = Run(chain, obstacles: null);
        Assert.True(result.Placements[1]!.AlongShift < 0);
        Assert.True(result.Placements[2]!.AlongShift > 0);
    }

    [Fact]
    public void IsolatedWallShortStaysOutOfBothRooms()
    {
        LayoutLabel[] chain = Contiguous(0.5, 10, 0.4, 10);
        LabelBox wall = CrossingWallOver(chain[1], tall: false);
        LabelLayoutResult result = Run(chain, wall);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.False(InFitSpan(result.Placements[1]!, chain[0]));
        Assert.False(InFitSpan(result.Placements[1]!, chain[2]));
        Assert.True(result.Placements[1]!.Row >= 1);
    }

    private static bool InFitSpan(LabelCandidate candidate, LayoutLabel fit)
    {
        double along = candidate.Position.Dot(fit.Along);
        double center = fit.DefaultPosition.Dot(fit.Along);
        return along >= center - (fit.Length * 0.5) && along <= center + (fit.Length * 0.5);
    }

    private static LabelBox CrossingWallOver(LayoutLabel label, bool tall)
    {
        double half = label.Length * 0.5;
        return tall
            ? new LabelBox(label.DefaultPosition.X - half, -2, label.DefaultPosition.X + half, 20)
            : new LabelBox(label.DefaultPosition.X - half, -0.05, label.DefaultPosition.X + half, 0.75);
    }

    private static LayoutLabel[] Contiguous(double width, params double[] lengths)
    {
        var labels = new LayoutLabel[lengths.Length];
        double start = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            double length = lengths[i];
            double center = start + (length / 2);
            labels[i] = new LayoutLabel(
                i, 0, i, length,
                new LabelPoint(center, 0), new LabelPoint(center, 0),
                new LabelPoint(1, 0), new LabelPoint(0, 1),
                width, 1, ChainKey: "c");
            start += length;
        }

        return labels;
    }

    private static LabelLayoutResult Run(IReadOnlyList<LayoutLabel> labels, LabelBox? obstacles)
    {
        IReadOnlyList<LabelBox> boxes = obstacles is { } wall ? [wall] : [];
        return LabelBatchLayout.Run(labels, Enumerable.Repeat(boxes, labels.Count).ToArray(), TimeSpan.FromMilliseconds(500));
    }
}
