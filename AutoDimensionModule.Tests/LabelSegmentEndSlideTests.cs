using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelSegmentEndSlideTests
{
    // 1455 case: the first step does not fit, the default is blocked; slide only as far as needed, not to the segment end.
    [Fact]
    public void FitSlidesJustPastObstacleNotToSegmentEnd()
    {
        // Length 6, width 3, height 1: room per side 1.0 < first step 1.25. Text spans x -1.5..1.5.
        var label = new LayoutLabel(0, 0, 0, 6, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "e", CharCount: 4);
        IReadOnlyList<LabelQuad> blockLeft = [new LabelQuad(new LabelPoint(-3.15, 0), new LabelPoint(1, 0), 1.85, 20)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [blockLeft]);

        LabelCandidate placed = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(0, placed.Row);
        // Obstacle ends at x = -1.3: the text needs 0.2, within the 0.1 H search precision, far below the 1.0 room.
        Assert.InRange(placed.AlongShift, 0.2 - 1e-9, 0.3 + 1e-9);
        LabelLayoutTestKit.AssertClear(result);
    }

    // No free line slot and only another chain's dimension line crosses: the text keeps its default, not a row.
    [Fact]
    public void FitStaysAtDefaultWhenOnlyDimensionLineBlocksTheLine()
    {
        var label = new LayoutLabel(0, 0, 0, 6, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "e", CharCount: 4);
        // A crossing line at x = 0 over the text height: every line slot (shift up to ±1.0) still covers it, rows do not.
        ChainDimensionLine crossing = new(1, new LabelQuad(new LabelPoint(0, 0.5), new LabelPoint(1, 0), 0.01, 0.55));

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[]], chainLines: [crossing]);

        LabelCandidate placed = Assert.IsType<LabelCandidate>(result.Placements[0]);
        Assert.Equal(0, placed.Row);
        Assert.Equal(0, placed.AlongShift, 9);
    }
}
