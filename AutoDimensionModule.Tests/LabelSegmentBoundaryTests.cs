using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelSegmentBoundaryTests
{
    [Fact]
    public void StandalonePlacementsNeverJumpOverAdjacentSegmentAcrossAllLabelKinds()
    {
        // Chain: FitLong(0) | Short(1) | FitMedium(2) | Short(3) | Short(4) | Short(5) | FitMedium(6) | EdgeShort(7)
        // Each segment has its near steps blocked so only distant steps would jump across an adjacent segment.
        double[] lengthsMm = [3200, 100, 600, 150, 100, 150, 700, 200];
        LayoutLabel[] chain = BuildContiguousChain(lengthsMm, widthMm: 440, heightMm: 330);
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.FitLong, roles[0].Kind);
        Assert.Equal(LabelKind.IsolatedShort, roles[1].Kind);
        Assert.Equal(LabelKind.FitMedium, roles[2].Kind);
        Assert.Equal(LabelKind.RowShort, roles[3].Kind);
        Assert.Equal(LabelKind.RowShort, roles[4].Kind);
        Assert.Equal(LabelKind.RowShort, roles[5].Kind);
        Assert.Equal(LabelKind.FitMedium, roles[6].Kind);
        Assert.Equal(LabelKind.EdgeShort, roles[7].Kind);

        // Block Row 0 and near steps on FitLong(0), FitMedium(2), FitMedium(6), and outward on EdgeShort(7).
        var row0AndLow = LabelQuad.FromBox(new XyBox(-100, -1, 100, UnitManager.MmToFoot(250)));
        var end7Center = chain[7].Origin.X;
        var blockNear0 = LabelQuad.FromBox(new XyBox(-100, -50, UnitManager.MmToFoot(2960), 50));
        var blockOutward7 = LabelQuad.FromBox(new XyBox(end7Center, -50, 100, 50));
        var blockNear2 = LabelQuad.FromBox(new XyBox(chain[2].Origin.X - UnitManager.MmToFoot(450), -50, chain[2].Origin.X + UnitManager.MmToFoot(450), 50));
        var blockNear6 = LabelQuad.FromBox(new XyBox(chain[6].Origin.X - UnitManager.MmToFoot(450), -50, chain[6].Origin.X + UnitManager.MmToFoot(450), 50));

        IReadOnlyList<LabelQuad>[] obstacles =
        [
            [row0AndLow, blockNear0],
            [],
            [row0AndLow, blockNear2],
            [],
            [],
            [],
            [row0AndLow, blockNear6],
            [row0AndLow, blockOutward7],
        ];

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, obstacles);

        Assert.NotNull(result.Placements[0]);

        for (int i = 0; i < chain.Length; i++)
        {
            if (result.Placements[i] is not { } chosen)
            {
                continue;
            }

            double minAllowed = i == 0 ? double.NegativeInfinity : chain[i - 1].Origin.X - (chain[i - 1].Length * 0.5);
            double maxAllowed = i == chain.Length - 1 ? double.PositiveInfinity : chain[i + 1].Origin.X + (chain[i + 1].Length * 0.5);
            bool insideNeighbor = chosen.Position.X >= minAllowed - LabelLayoutConfig.GeometryTolerance
                && chosen.Position.X <= maxAllowed + LabelLayoutConfig.GeometryTolerance;
            bool stackedInColumn = chosen.Row > 0 && result.Placements.Where((other, j) => j != i && other is not null)
                .Any(other => other!.Row < chosen.Row && Math.Abs(other.Position.X - chosen.Position.X) <= chain[i].AlongPitch + LabelLayoutConfig.GeometryTolerance);
            Assert.True(insideNeighbor || stackedInColumn,
                $"Label {i} ({roles[i].Kind}) jumped past adjacent segment to X={UnitManager.FootToMm(chosen.Position.X):0} mm (allowed [{UnitManager.FootToMm(minAllowed):0}, {UnitManager.FootToMm(maxAllowed):0}]) without stacking in a column.");
        }
    }

    [Fact]
    public void ColumnRemainsAllowedAcrossIntermediateSegment()
    {
        // Mirrors 7038222[0..3]: 200 | 1400 | 100 | 3200.
        // [0] moves outward on Row 0; [1] stays on Row 0; [2] (100 mm) may stack in a column over [0] across [1].
        LayoutLabel[] chain = BuildContiguousChain([200, 1400, 100, 3200], widthMm: 439, heightMm: 330);
        LabelQuad blockMidAndRight = LabelQuad.FromBox(new XyBox(
            chain[1].Origin.X - (chain[1].Length * 0.4), -50,
            chain[3].Origin.X + (chain[3].Length * 0.5), 50));

        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, empty, [blockMidAndRight], empty]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate anchor = Assert.IsType<LabelCandidate>(result.Placements[0]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(0, anchor.Row);
        Assert.True(stacked.Row > 0);
        Assert.Equal(anchor.Position.X, stacked.Position.X, 6);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void HerringboneRemainsAllowedAcrossIntermediateSegment()
    {
        LayoutLabel[] chain = BuildContiguousChain([200, 1400, 100, 3200], widthMm: 439, heightMm: 330);
        LabelQuad blockMidAndRight = LabelQuad.FromBox(new XyBox(
            chain[1].Origin.X - (chain[1].Length * 0.4), -50,
            chain[3].Origin.X + (chain[3].Length * 0.5), 50));
        double zeroX = chain[0].Origin.X - UnitManager.MmToFoot(439);
        // Overlaps exact column [zeroX - 219.5, zeroX + 219.5] and +0.5H herringbone, leaving -0.5H herringbone [zeroX - 384.5, zeroX + 54.5] clear.
        LabelQuad blockColumn = LabelQuad.FromBox(new XyBox(
            zeroX + UnitManager.MmToFoot(100), -50,
            zeroX + UnitManager.MmToFoot(150), 50));

        IReadOnlyList<LabelQuad> empty = [];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, [empty, empty, [blockMidAndRight, blockColumn], empty]);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate anchor = Assert.IsType<LabelCandidate>(result.Placements[0]);
        LabelCandidate stacked = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(0, anchor.Row);
        Assert.True(stacked.Row > 0);
        Assert.Equal(chain[2].AlongPitch, Math.Abs(stacked.Position.X - anchor.Position.X), 6);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void ThreeShortSegmentsBetweenFitsStackInteriorInColumnWithoutJumpingOverNeighborFit()
    {
        // Mirrors 7038222[3..7]: Fit(1500) | 100 | 150 | 100 | Fit(700).
        // [1] stays on Fit(0), [3] stays within Fit(4) (700 mm, never step 5 = 1099 mm past it),
        // and middle [2] stacks in a column at Row 2 above [1] or [3].
        LayoutLabel[] chain = BuildContiguousChain([1500, 100, 150, 100, 700], widthMm: 439, heightMm: 330);
        double rightTick = chain[4].Origin.X + (chain[4].Length * 0.5);

        LabelLayoutResult result = LabelLayoutTestKit.Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate rightShort = Assert.IsType<LabelCandidate>(result.Placements[3]);
        Assert.True(rightShort.Position.X <= rightTick + LabelLayoutConfig.GeometryTolerance);
        LabelCandidate middleShort = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.True(middleShort.Row >= 2);
        LabelLayoutTestKit.AssertClear(result);
    }

    private static LayoutLabel[] BuildContiguousChain(double[] lengthsMm, double widthMm, double heightMm)
    {
        var chain = new LayoutLabel[lengthsMm.Length];
        double xMm = 0;
        for (int i = 0; i < lengthsMm.Length; i++)
        {
            double lengthMm = lengthsMm[i];
            double center = UnitManager.MmToFoot(xMm + (lengthMm * 0.5));
            int chars = lengthMm < 100 ? 2 : lengthMm < 1000 ? 3 : 4;
            chain[i] = new LayoutLabel(
                i, 0, i,
                UnitManager.MmToFoot(lengthMm),
                new LabelPoint(center, 0),
                new LabelPoint(center, 0),
                new LabelPoint(1, 0),
                new LabelPoint(0, 1),
                UnitManager.MmToFoot(widthMm),
                UnitManager.MmToFoot(heightMm),
                ChainKey: "seg",
                CharCount: chars);
            xMm += lengthMm;
        }

        return chain;
    }
}
