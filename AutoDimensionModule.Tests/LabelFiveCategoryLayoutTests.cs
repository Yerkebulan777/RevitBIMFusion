using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelFiveCategoryLayoutTests
{
    [Fact]
    public void PlacementOrderFollowsFiveCategoriesStrictPriority()
    {
        LayoutLabel[] chain =
        [
            MakeLabel(0, 0, 0, UnitManager.MmToFoot(1800), widthMm: 600),
            MakeLabel(1, 1, 10, UnitManager.MmToFoot(3200), widthMm: 600),
            MakeLabel(2, 2, 14, UnitManager.MmToFoot(200), widthMm: 600),
            MakeLabel(3, 3, 25, UnitManager.MmToFoot(3000), widthMm: 600),
            MakeLabel(4, 4, 30, UnitManager.MmToFoot(200), widthMm: 600),
            MakeLabel(5, 5, 31, UnitManager.MmToFoot(200), widthMm: 600),
            MakeLabel(6, 6, 32, UnitManager.MmToFoot(200), widthMm: 600),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(LabelKind.FitMedium, roles[0].Kind);
        Assert.Equal(LabelKind.FitLong, roles[1].Kind);
        Assert.Equal(LabelKind.IsolatedShort, roles[2].Kind);
        Assert.Equal(LabelKind.FitLong, roles[3].Kind);
        Assert.Equal(LabelKind.RowShort, roles[4].Kind);
        Assert.Equal(LabelKind.RowShort, roles[5].Kind);
        Assert.Equal(LabelKind.EdgeShort, roles[6].Kind);

        LabelLayoutResult result = LabelLayoutTestKit.Run(chain);
        Assert.Equal(0, result.UnresolvedCount);
        IReadOnlyList<LabelTrace> traces = result.Traces!;
        int maxFitLong = Math.Max(traces[1].Rank, traces[3].Rank);
        int fitMediumRank = traces[0].Rank;
        int chainEndRank = traces[6].Rank;
        int isolatedRank = traces[2].Rank;
        int minRowShort = Math.Min(traces[4].Rank, traces[5].Rank);
        Assert.True(maxFitLong < fitMediumRank);
        Assert.True(fitMediumRank < chainEndRank);
        Assert.True(chainEndRank < isolatedRank);
        Assert.True(isolatedRank < minRowShort);
    }

    [Fact]
    public void DepthOneRepairDoesNotDisplaceHigherCategory()
    {
        // FitLong (0) is already placed; competing FitMedium (1) tries to occupy the same space and must not displace FitLong.
        LayoutLabel[] labels =
        [
            MakeLabel(0, 0, 0, UnitManager.MmToFoot(3200), widthMm: 900) with { ChainId = 0, ChainKey = "a" },
            MakeLabel(1, 0, 0.2, UnitManager.MmToFoot(1800), widthMm: 900) with { ChainId = 1, ChainKey = "b" },
        ];
        LabelLayoutResult result = LabelLayoutTestKit.Run(labels);
        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.Equal(0, result.Placements[0]!.AlongShift, 9);
        Assert.NotEqual(0, result.Placements[1]!.AlongShift);
        Assert.Equal(-1, result.Traces![0].SwappedWith);
    }

    [Fact]
    public void FitAlongSegmentUses50And100And150MmEndGapsByBand()
    {
        Assert.Equal(UnitManager.MmToFoot(50), LabelLayoutConfig.CalculateFitSegmentEndGap(1), 9);
        Assert.Equal(UnitManager.MmToFoot(50), LabelLayoutConfig.CalculateFitSegmentEndGap(5), 9);
        Assert.Equal(UnitManager.MmToFoot(100), LabelLayoutConfig.CalculateFitSegmentEndGap(6), 9);
        Assert.Equal(UnitManager.MmToFoot(100), LabelLayoutConfig.CalculateFitSegmentEndGap(7), 9);
        Assert.Equal(UnitManager.MmToFoot(150), LabelLayoutConfig.CalculateFitSegmentEndGap(8), 9);
        Assert.Equal(UnitManager.MmToFoot(150), LabelLayoutConfig.CalculateFitSegmentEndGap(9), 9);

        // Pitch = 0.5 * 200 = 100 mm -> offsets: 1..5=400..800, 6..7=900..1000, 8..9=1100..1200.
        // At 2750 mm length (halfSlack = 1175 mm): 6..7 limit is 1075 (fits 7=1000), 8..9 limit is 1025 (rejects 8=1100).
        LayoutLabel fit = new(
            0, 0, 0, UnitManager.MmToFoot(2750),
            new LabelPoint(0, 0), new LabelPoint(0, 0),
            new LabelPoint(1, 0), new LabelPoint(0, 1),
            UnitManager.MmToFoot(400), UnitManager.MmToFoot(200),
            ChainKey: "f");
        LabelRole role = LabelClassifier.ClassifyLabels([fit])[0];
        int[] row0Steps = [.. LabelCandidates.BuildCandidates(fit, role)
            .Where(c => c.Row == 0 && !c.IsNeighborLine && c.Step > 0)
            .Select(c => c.Step)
            .Distinct()
            .OrderBy(s => s)];
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], row0Steps);

        // Increase length to 2900 mm (halfSlack = 1250 mm): 8..9 limit is 1100 -> step 8 fits (step 9 = 1200 rejected).
        LayoutLabel widerFit = fit with { Length = UnitManager.MmToFoot(2900) };
        int[] widerSteps = [.. LabelCandidates.BuildCandidates(widerFit, role)
            .Where(c => c.Row == 0 && !c.IsNeighborLine && c.Step > 0)
            .Select(c => c.Step)
            .Distinct()
            .OrderBy(s => s)];
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], widerSteps);
    }

    [Fact]
    public void FitSpillsThreeStepsOntoAdjacentFitLongOnlyThenAlternatesRowsPlusMinusOneToThree()
    {
        LayoutLabel[] chain =
        [
            MakeLabel(0, 0, -5, UnitManager.MmToFoot(3200)),
            MakeLabel(1, 1, 0, UnitManager.MmToFoot(1200)),
            MakeLabel(2, 2, 5, UnitManager.MmToFoot(2000)),
        ];
        LabelRole[] roles = LabelClassifier.ClassifyLabels(chain);
        Assert.Equal(AlongDirection.Negative, roles[1].LineDirections);

        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(chain[1], roles[1]);
        LabelCandidate[] neighborSpill = [.. candidates.Where(c => c.Row == 0 && c.IsNeighborLine)];
        Assert.Equal([1, 2, 3], [.. neighborSpill.Select(c => c.Step)]);
        Assert.All(neighborSpill, c => Assert.True(c.AlongShift < 0));

        (int Side, int Row)[] raisedOrder = [.. candidates
            .Where(c => c.Row > 0)
            .Select(c => (c.Side, c.Row))
            .Distinct()];
        Assert.Equal([(1, 1), (-1, 1), (1, 2), (-1, 2), (1, 3), (-1, 3)], raisedOrder);
    }

    [Fact]
    public void EdgeShortCandidateOrderMatchesOutwardInwardAndRows()
    {
        LayoutLabel[] chain =
        [
            MakeLabel(0, 0, 0, UnitManager.MmToFoot(200)),
            MakeLabel(1, 1, 8, UnitManager.MmToFoot(3200)),
        ];
        LabelRole edgeRole = LabelClassifier.ClassifyLabels(chain)[0];
        Assert.Equal(LabelKind.EdgeShort, edgeRole.Kind);
        Assert.Equal(AlongDirection.Positive, edgeRole.LineDirections);

        IReadOnlyList<LabelCandidate> candidates = LabelCandidates.BuildCandidates(chain[0], edgeRole);
        LabelCandidate[] row0 = [.. candidates.Where(c => c.Row == 0)];
        Assert.Equal<(int, bool)[]>(
            [(1, false), (2, false), (3, false), (1, true), (2, true), (3, true), (4, false), (5, false), (6, false), (7, false)],
            [.. row0.Select(c => (c.Step, c.IsNeighborLine))]);

        (int Side, int Row)[] raisedOrder = [.. candidates
            .Where(c => c.Row > 0)
            .Select(c => (c.Side, c.Row))
            .Distinct()];
        Assert.Equal([(1, 1), (-1, 1), (1, 2), (-1, 2), (1, 3), (-1, 3)], raisedOrder);
    }

    [Fact]
    public void ShortRaisedRowsOrderMatchesSpecification()
    {
        LayoutLabel[] chain =
        [
            MakeLabel(0, 0, -5, UnitManager.MmToFoot(1200)),
            MakeLabel(1, 1, 0, UnitManager.MmToFoot(200)),
            MakeLabel(2, 2, 5, UnitManager.MmToFoot(1200)),
        ];
        LabelRole role = LabelClassifier.ClassifyLabels(chain)[1];
        Assert.Equal(LabelKind.IsolatedShort, role.Kind);

        (int Side, int Row, int MaxStep)[] bands = [.. LabelCandidates.BuildCandidates(chain[1], role)
            .Where(c => c.Row > 0)
            .GroupBy(c => (c.Side, c.Row))
            .Select(g => (g.Key.Side, g.Key.Row, g.Max(c => c.Step)))];
        Assert.Equal(
            new[] { (1, 1, 5), (-1, 1, 5), (1, 2, 5), (1, 3, 5), (1, 4, 3), (1, 5, 3), (-1, 2, 3), (-1, 3, 3) },
            bands);
    }

    [Fact]
    public void RaisedPlacementsAlwaysKeepNonZeroAlongShiftAndColumnRespectsThreeHToleranceAndFiveRowCap()
    {
        // Row > 0 never receives AlongShift == 0 even if centered above an obstacle or stacked anchor.
        LayoutLabel centerAligned = MakeLabel(0, 0, 0, UnitManager.MmToFoot(200));
        LabelLayoutResult singleResult = LabelLayoutTestKit.Run([centerAligned]);
        Assert.All(singleResult.Placements.Where(p => p is { Row: > 0 }),
            p => Assert.True(Math.Abs(p!.AlongShift) > LabelLayoutConfig.GeometryTolerance));

        // 7 tiny segments stacked over the same anchor peak at MaxRows = 5 (never Row > 5).
        LayoutLabel[] packed = [.. Enumerable.Range(0, 7).Select(i => MakeLabel(i, i, i * 0.25, UnitManager.MmToFoot(200)))];
        LabelLayoutResult packedResult = LabelLayoutTestKit.Run(packed);
        Assert.Equal(0, packedResult.UnresolvedCount);
        Assert.All(packedResult.Placements, p => Assert.InRange(p!.Row, 0, LabelLayoutConfig.MaxRows));
        Assert.All(packedResult.Placements.Where(p => p is { Row: > 0 }),
            p => Assert.True(Math.Abs(p!.AlongShift) > LabelLayoutConfig.GeometryTolerance));
    }

    [Fact]
    public void FineNeighborShiftsCover25To300MmAndDetectBlockedFitChain()
    {
        Assert.Equal(
            new (double, double)[] { (25, 250), (50, 500), (100, 1000), (150, 1500), (200, 2000), (250, 2500), (300, 3000) },
            PlanEvaluation.FineNeighborShifts);

        // Victim FitMedium (ChainId 20) default slot and along-segment slots are blocked by blocker chain (ChainId 10)
        // placed text, bumping the victim off Row 0 and recording ChainId 10 in BlockingLineChains.
        LayoutLabel[] labels =
        [
            MakeLabel(0, 0, 0, UnitManager.MmToFoot(3200), widthMm: 2200) with { ChainId = 10, ChainKey = "b" },
            MakeLabel(1, 0, 0, UnitManager.MmToFoot(1200), widthMm: 600) with { ChainId = 20, ChainKey = "v" },
        ];
        LabelLayoutResult arranged = LabelLayoutTestKit.Run(labels);
        Assert.True(arranged.Placements[1]!.Row > 0);
        (int blockedFits, List<int> blockerChainIndexes) = PlanEvaluation.FindBlockedFitBlockers((labels, arranged), [10, 20]);
        Assert.Equal(1, blockedFits);
        Assert.Contains(0, blockerChainIndexes);
    }

    [Fact]
    public void DimensionLineBlockedFitMarksLineFallbackAndReportsBlockerChain()
    {
        LayoutLabel fit = MakeLabel(0, 0, 0, UnitManager.MmToFoot(3500), widthMm: 800) with { ChainId = 20, ChainKey = "v" };
        // Obstacle blocks along-segment slots (1..9) on row 0 and all raised rows (+1..+3, -1..-3),
        // leaving only (0, 0) crossed by blocker ChainId 10's dimension line -> IsBlockedOnlyByDimensionLines.
        LabelQuad alongLeft = LabelQuad.FromBox(new XyBox(-20, -0.5, -UnitManager.MmToFoot(450), 1.5));
        LabelQuad alongRight = LabelQuad.FromBox(new XyBox(UnitManager.MmToFoot(450), -0.5, 20, 1.5));
        LabelQuad raisedAbove = LabelQuad.FromBox(new XyBox(-20, UnitManager.MmToFoot(300), 20, 20));
        LabelQuad raisedBelow = LabelQuad.FromBox(new XyBox(-20, -20, 20, -UnitManager.MmToFoot(200)));
        ChainDimensionLine blockerLine = new(10, LabelGeometry.CreateDimensionLineQuad(-5000, 5000, 150, 1, 0));

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels([fit], [[alongLeft, alongRight, raisedAbove, raisedBelow]], chainLines: [blockerLine]);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.True(result.Traces![0].FitFallback);
        Assert.True(result.Traces[0].LineFirst);
        (int blockedFits, List<int> blockerChainIndexes) = PlanEvaluation.FindBlockedFitBlockers(([fit], result), [10, 20]);
        Assert.Equal(1, blockedFits);
        Assert.Contains(0, blockerChainIndexes);
    }

    [Fact]
    public void SideMinusOneStacksAboveRowZeroAnchorWhenSidePlusOneIsBlocked()
    {
        LayoutLabel anchor = MakeLabel(0, 0, 0, UnitManager.MmToFoot(4000), widthMm: 600);
        double anchorShiftedX = UnitManager.MmToFoot(600);
        // Short segment near (within ±3H of) the anchor's shifted row-0 position, with non-zero AlongShift when aligned to it.
        LayoutLabel shortSeg = MakeLabel(1, 1, anchorShiftedX + UnitManager.MmToFoot(150), UnitManager.MmToFoot(200), widthMm: 600);
        // Block (0,0) of anchor so it shifts +600mm on row 0; block all Side=+1 above it and block shortSeg's on-line moves.
        LabelQuad staffBlock = LabelQuad.FromBox(new XyBox(-0.5, -0.1, 0.5, 1.0));
        LabelQuad sidePlusBlock = LabelQuad.FromBox(new XyBox(-10, UnitManager.MmToFoot(250), 10, 20));
        LabelQuad shortLineBlock = LabelQuad.FromBox(new XyBox(-10, -0.1, 10, UnitManager.MmToFoot(240)));

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(
            [anchor, shortSeg],
            [[staffBlock, sidePlusBlock], [sidePlusBlock, shortLineBlock]]);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(0, result.Placements[0]!.Row);
        Assert.True(result.Placements[0]!.AlongShift > 0);
        Assert.Equal(-1, result.Placements[1]!.Side);
        Assert.Equal(1, result.Placements[1]!.Row);
        Assert.True(Math.Abs(result.Placements[1]!.AlongShift) > LabelLayoutConfig.GeometryTolerance);
        Assert.Equal(result.Placements[0]!.Position.X, result.Placements[1]!.Position.X, 6);
    }

    [Fact]
    public void ZeroDeltaOverLowerRaisedAnchorStillUsesHerringbone()
    {
        // Anchor (0) moves to Row 1 at X == upper's DefaultPosition.X (0) because negative X is blocked for anchor.
        // Upper cannot take Row 1 (blocked), and exact column (shift == 0) in Row 2 is forbidden, so upper herringbones ±AlongPitch.
        LayoutLabel anchor = MakeLabel(0, 0, -UnitManager.MmToFoot(400), UnitManager.MmToFoot(200), widthMm: 400);
        LayoutLabel upper = MakeLabel(1, 1, 0, UnitManager.MmToFoot(200), widthMm: 400) with
        {
            Origin = new LabelPoint(UnitManager.MmToFoot(450), 0),
            DefaultPosition = new LabelPoint(0, 0),
        };
        LabelQuad row0Block = LabelQuad.FromBox(new XyBox(-15, -0.1, 15, UnitManager.MmToFoot(220)));
        LabelQuad anchorLeftBlock = LabelQuad.FromBox(new XyBox(-15, UnitManager.MmToFoot(220), -UnitManager.MmToFoot(250), 15));
        LabelQuad anchorRow3Block = LabelQuad.FromBox(new XyBox(-15, UnitManager.MmToFoot(700), 15, 15));
        LabelQuad upperRow1Block = LabelQuad.FromBox(new XyBox(-15, UnitManager.MmToFoot(220), 15, UnitManager.MmToFoot(450)));
        LabelQuad belowBlock = LabelQuad.FromBox(new XyBox(-15, -15, 15, -0.2));

        LabelLayoutResult result = LabelBatchLayout.ArrangeLabels(
            [anchor, upper],
            [[row0Block, anchorLeftBlock, anchorRow3Block, belowBlock], [row0Block, upperRow1Block, belowBlock]]);

        Assert.Equal(0, result.UnresolvedCount);
        Assert.Equal(1, result.Placements[0]!.Row);
        Assert.Equal(0, result.Placements[0]!.Position.X, 6);
        Assert.Equal(2, result.Placements[1]!.Row);
        Assert.True(Math.Abs(result.Placements[1]!.AlongShift) > LabelLayoutConfig.GeometryTolerance);
        Assert.Equal(upper.AlongPitch, Math.Abs(result.Placements[1]!.AlongShift), 6);
    }

    private static LayoutLabel MakeLabel(int id, int seq, double x, double length, double? widthMm = null)
    {
        double width = UnitManager.MmToFoot(widthMm ?? 600);
        double height = UnitManager.MmToFoot(200);
        return new LayoutLabel(id, 0, seq, length, new LabelPoint(x, 0), new LabelPoint(x, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), width, height, ChainKey: "c");
    }
}
