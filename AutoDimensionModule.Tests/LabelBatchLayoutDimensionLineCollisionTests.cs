using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LabelBatchLayoutDimensionLineCollisionTests
{
    [Fact]
    public void OwnDimensionLineDoesNotBlockRow0Candidate()
    {
        // Label on chain 0 at (0, 0)
        LayoutLabel label = new(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c0");
        LabelQuad ownLineQuad = new(new LabelPoint(0, 0), new LabelPoint(1, 0), 5, 0.05);
        ChainDimensionLine[] chainLines = [new(0, ownLineQuad)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[]], chainLines: chainLines);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.NotNull(result.Placements[0]);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.Equal(1, result.Placements[0]!.Side);
    }

    [Fact]
    public void NeighborDimensionLineBlocksRow0Candidate()
    {
        // Label on chain 0 at (0, 0). Its frame will be around y = 0.3 to 0.7.
        LayoutLabel label = new(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c0");
        LabelCandidate defaultCandidate = LabelCandidates.CreateDefaultCandidate(label);
        // Place neighbor dimension line (Chain 1) crossing directly through the default frame position
        LabelQuad neighborLineQuad = new(defaultCandidate.Frame.Center, new LabelPoint(0, 1), 5, 0.05);
        ChainDimensionLine[] chainLines = [new(1, neighborLineQuad)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[]], chainLines: chainLines);

        Assert.NotNull(result.Placements[0]);
        // Default candidate must NOT be chosen because it collides with neighbor's dimension line
        Assert.False(result.Placements[0]!.Frame.Intersects(neighborLineQuad));
    }

    [Fact]
    public void FirstBlockingLineWinsWhenAnotherLineIsVisitedFirst()
    {
        var label = new LayoutLabel(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0),
            new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c0");
        LabelPoint center = LabelCandidates.CreateDefaultCandidate(label).Frame.Center;
        var nearby = new LabelQuad(center, new LabelPoint(0, 1), 5, 0.05);
        // The long line is in the index's oversized list, visited after the nearby line.
        LabelQuad oversized = nearby with { HalfWidth = 2000 };
        ChainDimensionLine[] lines = [new(7, oversized), new(2, nearby)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[]], chainLines: lines);

        Assert.Equal([7], result.Traces![0].BlockingLineChains);
    }

    [Fact]
    public void OwnDimensionLineBlocksRowCandidateWhenIntersects()
    {
        // If own dimension line is positioned where a row candidate would land, that row candidate must be blocked.
        LayoutLabel label = new(0, 0, 0, 10, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 3, 1, ChainKey: "c0");
        // Completely block row 0 with a wall obstacle so it must go to rows
        LabelQuad wallOnLine = LabelQuad.FromBox(new XyBox(-10, -1, 10, 1));
        // Place own dimension line in row 1
        LabelPoint row1Pos = label.DefaultPosition + (label.Normal * LabelLayoutConfig.CalculateRowOffset(1, label.Height, label.RowPitch));
        LabelQuad ownLineInRow1 = new(row1Pos, new LabelPoint(1, 0), 10, 0.05);

        ChainDimensionLine[] chainLines = [new(0, ownLineInRow1)];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([label], [[wallOnLine]], chainLines: chainLines);

        if (result.Placements[0] is { } placed)
        {
            Assert.False(placed.Frame.Intersects(ownLineInRow1));
        }
    }
}
