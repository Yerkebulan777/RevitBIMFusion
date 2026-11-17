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

    [Fact]
    public void ShortNextToMediumFitDoesNotJumpOverFitIntoFarEdgeColumn()
    {
        // Mirrors 7045050[10..12]: FitMedium(1000) | 200 | 300 | 650 | 80.
        // 300 prefers Positive toward 650 and 80; 80 slides +293 mm (+1133 mm from 300),
        // within 3H of 300's +439 mm probe, yet 300 must take its own Row 1 slot above 650 instead of jumping across 650.
        LayoutLabel[] chain = BuildContiguousChain([1000, 200, 300, 650, 80], widthMm: 439, heightMm: 330);
        chain[4] = chain[4] with { Width = UnitManager.MmToFoot(293) };

        LabelLayoutResult result = LabelLayoutTestKit.Run(chain);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate threeHundred = Assert.IsType<LabelCandidate>(result.Placements[2]);
        LabelCandidate sixFifty = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate eighty = Assert.IsType<LabelCandidate>(result.Placements[4]);
        Assert.Equal(0, sixFifty.Row);
        Assert.Equal(0, eighty.Row);
        Assert.Equal(1, threeHundred.Row);
        Assert.Equal(UnitManager.MmToFoot(439), threeHundred.AlongShift, 4);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void BlockedRow1AboveMediumFitPrefersCloserDeferredAnchorOverFarEdge()
    {
        // 80(0) | 650(1) | 300(2) | 750(3) | 80(4):
        // Both 80(0) (-1133 mm) and 80(4) (+1233 mm) stay on Row 0, and 300(2) probes Row 2 (+439 mm then -439 mm)
        // because Row 1 is blocked. Since anchor.Row (0) < probe.Row - 1 (1), neither enters as a priority anchor;
        // both enter deferredAnchors (+1233 first, -1133 second), and DrainDeferredAnchors must choose closer 80(0).
        LayoutLabel[] chain = BuildContiguousChain([80, 650, 300, 750, 80], widthMm: 439, heightMm: 330);
        chain[0] = chain[0] with { Width = UnitManager.MmToFoot(293) };
        chain[4] = chain[4] with { Width = UnitManager.MmToFoot(293) };
        double center2 = chain[2].DefaultPosition.X;
        LabelQuad blockRow1BothSides = LabelQuad.FromBox(new XyBox(
            center2 - UnitManager.MmToFoot(2000), -UnitManager.MmToFoot(750),
            center2 + UnitManager.MmToFoot(2000), UnitManager.MmToFoot(750)));
        LabelQuad blockRow2Middle = LabelQuad.FromBox(new XyBox(
            center2 - UnitManager.MmToFoot(900), UnitManager.MmToFoot(700),
            center2 + UnitManager.MmToFoot(900), UnitManager.MmToFoot(1250)));

        IReadOnlyList<LabelQuad>[] obstacles = [[], [], [blockRow1BothSides, blockRow2Middle], [], []];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, obstacles);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate leftEdge = Assert.IsType<LabelCandidate>(result.Placements[0]);
        LabelCandidate rightEdge = Assert.IsType<LabelCandidate>(result.Placements[4]);
        LabelCandidate threeHundred = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(0, leftEdge.Row);
        Assert.Equal(0, rightEdge.Row);
        Assert.Equal(2, threeHundred.Row);
        Assert.Equal(leftEdge.Position.X, threeHundred.Position.X, 6);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void BlockedRow1OnOwnSideTriesOppositeSideBeforeEscalatingToRow2OverFarAnchor()
    {
        // Mirrors 7044985[4..8]: Fit(1153) | 122 | 100 | 1625 | 100.
        // Crossing line blocks Row 1 Side +1 (+439..+769) near 100(2); 1625(3) shifts +470 (+1333 from 100(2)),
        // and 100(4) occupies Row 1 above 1625(3). With Side -1 free on Row 1, 100(2) must take Side -1 Row 1
        // instead of escalating to Row 2 at +1333 mm over 100(4).
        LayoutLabel[] chain = BuildContiguousChain([1153, 122, 100, 1625, 100], widthMm: 439, heightMm: 330);
        chain[0] = chain[0] with { Width = UnitManager.MmToFoot(585) };
        chain[3] = chain[3] with { Width = UnitManager.MmToFoot(585) };
        double center2 = chain[2].DefaultPosition.X;
        double center3 = chain[3].DefaultPosition.X;
        double center4 = chain[4].DefaultPosition.X;
        LabelQuad blockFit3Center = LabelQuad.FromBox(new XyBox(
            center3 - UnitManager.MmToFoot(750), -50,
            center3 + UnitManager.MmToFoot(100), UnitManager.MmToFoot(250)));
        LabelQuad blockEdge4Outward = LabelQuad.FromBox(new XyBox(
            center4, -50,
            center4 + UnitManager.MmToFoot(3000), UnitManager.MmToFoot(250)));
        LabelQuad blockSide1Near2 = LabelQuad.FromBox(new XyBox(
            center2 + UnitManager.MmToFoot(200), UnitManager.MmToFoot(200),
            center2 + UnitManager.MmToFoot(900), UnitManager.MmToFoot(700)));

        IReadOnlyList<LabelQuad>[] obstacles = [[], [], [blockSide1Near2], [blockFit3Center], [blockEdge4Outward]];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, obstacles);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate fit1625 = Assert.IsType<LabelCandidate>(result.Placements[3]);
        LabelCandidate edge100 = Assert.IsType<LabelCandidate>(result.Placements[4]);
        LabelCandidate hundred = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(0, fit1625.Row);
        Assert.True(fit1625.AlongShift > 0);
        Assert.Equal(1, edge100.Row);
        Assert.Equal(1, hundred.Row);
        Assert.Equal(-1, hundred.Side);
        Assert.Equal(UnitManager.MmToFoot(439), hundred.AlongShift, 4);
        LabelLayoutTestKit.AssertClear(result);
    }

    [Fact]
    public void BlockedRow1EverywherePlacesCloserOnRow2BeforeFarColumn()
    {
        // Same 7044985[4..8] layout, with a crossing dimension line at +500 mm (blocking Row 1..2 up to +604 mm)
        // and its Row 1 text blocking Row 1 up to +830 mm, plus wall blocking Row 1 Side -1 (+).
        // 100(2) must not jump +1333 mm to Row 2 over 100(4); it takes Row 2 Step 3 (+769 mm).
        LayoutLabel[] chain = BuildContiguousChain([1153, 122, 100, 1625, 100], widthMm: 439, heightMm: 330);
        chain[0] = chain[0] with { Width = UnitManager.MmToFoot(585) };
        chain[3] = chain[3] with { Width = UnitManager.MmToFoot(585) };
        double center2 = chain[2].DefaultPosition.X;
        double center3 = chain[3].DefaultPosition.X;
        double center4 = chain[4].DefaultPosition.X;
        LabelQuad blockFit3Center = LabelQuad.FromBox(new XyBox(
            center3 - UnitManager.MmToFoot(750), -50,
            center3 + UnitManager.MmToFoot(100), UnitManager.MmToFoot(250)));
        LabelQuad blockEdge4Outward = LabelQuad.FromBox(new XyBox(
            center4, -50,
            center4 + UnitManager.MmToFoot(3000), UnitManager.MmToFoot(250)));
        LabelQuad crossingLine = LabelQuad.FromBox(new XyBox(
            center2 + UnitManager.MmToFoot(499), UnitManager.MmToFoot(200),
            center2 + UnitManager.MmToFoot(501), UnitManager.MmToFoot(1200)));
        LabelQuad crossingRow1Text = LabelQuad.FromBox(new XyBox(
            center2 + UnitManager.MmToFoot(500), UnitManager.MmToFoot(200),
            center2 + UnitManager.MmToFoot(830), UnitManager.MmToFoot(650)));
        LabelQuad wallOppositeSide = LabelQuad.FromBox(new XyBox(
            center2 + UnitManager.MmToFoot(50), -UnitManager.MmToFoot(700),
            center2 + UnitManager.MmToFoot(1700), -UnitManager.MmToFoot(200)));

        IReadOnlyList<LabelQuad>[] obstacles = [[], [], [crossingLine, crossingRow1Text, wallOppositeSide], [blockFit3Center], [blockEdge4Outward]];
        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(chain, obstacles);

        Assert.Equal(0, result.UnresolvedCount);
        LabelCandidate hundred = Assert.IsType<LabelCandidate>(result.Placements[2]);
        Assert.Equal(2, hundred.Row);
        Assert.Equal(1, hundred.Side);
        Assert.Equal(UnitManager.MmToFoot(769), hundred.AlongShift, 4);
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
