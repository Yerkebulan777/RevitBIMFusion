using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionAnalysisLayoutTests
{
    [Fact]
    public void AppliedFactKeepsExactAdaptedFrameAndSolverRow()
    {
        LayoutLabel label = Label();
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate chosen = LabelCandidates.CreateColumnCandidate(label, snapshot, 3);
        LabelFact fact = LabelFact.FromLayout(snapshot, chosen, applied: true, collisions: 9);

        Assert.Equal(chosen, fact.Placement);
        Assert.Equal(chosen.Frame.HalfWidth * 2 * 304.8, fact.WidthMm, 8);
        Assert.Equal(chosen.Frame.HalfHeight * 2 * 304.8, fact.HeightMm, 8);
        Assert.Equal(3, fact.Placement!.Row);
        Assert.False(fact.Unresolved);
        Assert.Equal(9, fact.Collisions);
    }

    [Fact]
    public void UnappliedComponentUsesSnapshotEvenWhenSolverFoundCandidate()
    {
        LayoutLabel label = Label();
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate chosen = LabelCandidates.CreateColumnCandidate(label, snapshot, 3);
        LabelFact fact = LabelFact.FromLayout(snapshot, chosen, applied: false, collisions: 2);

        Assert.Equal(snapshot, fact.Placement);
        Assert.True(fact.Unresolved);
    }

    [Fact]
    public void DenseButSuccessfullyPlacedChainIsNotReportedAsUnplaced()
    {
        ChainFact chain = Chain(1, [Placed(0), Placed(2)]) with { FrontGapMm = 1 };
        ChainVerdict verdict = Assert.Single(DimensionAnalysis.Analyze([chain]));

        Assert.True(verdict.Density > 1);
        Assert.Equal(2, verdict.RowsUsed);
    }

    [Fact]
    public void TextConflictsIncludeLabelsOfSameChain()
    {
        ChainVerdict verdict = Assert.Single(DimensionAnalysis.Analyze([Chain(1, [Placed(0), Placed(0)])]));
        Assert.Equal(1, verdict.Tight);
        Assert.Contains(DimensionAnalysis.BuildRecommendations(verdict), text => text.Contains("пересечения текста", StringComparison.Ordinal));
    }

    [Fact]
    public void CloseChainAxesDoNotImplyTextConflict()
    {
        ChainFact first = Chain(1, [Placed(0)]);
        ChainFact second = Chain(2, [Placed(0, 10)]);
        Assert.All(DimensionAnalysis.Analyze([first, second]), verdict => Assert.Equal(0, verdict.Tight));
    }

    [Fact]
    public void RotatedFramesUseSolverSatInsteadOfBoundingBoxes()
    {
        double q = Math.Sqrt(0.5);
        LabelCandidate first = Placed(0).Placement! with { Frame = new LabelQuad(new LabelPoint(0, 0), new LabelPoint(q, q), 2, 0.1) };
        LabelCandidate second = first with { Frame = first.Frame with { Center = new LabelPoint(-0.4, 0.4) } };
        Assert.True(first.Frame.Bounds.Intersects(second.Frame.Bounds));
        Assert.False(LabelGeometry.Conflicts(first, second));
        Assert.All(DimensionAnalysis.Analyze([Chain(1, [Fact(first)]), Chain(2, [Fact(second)])]), verdict => Assert.Equal(0, verdict.Tight));
    }

    [Fact]
    public void ReportShowsActualRowsAndObstacleConflictWithoutWallCapacityGuess()
    {
        var document = new CommonUtils.FileSystem.MarkdownDocument();
        LabelFact fact = Placed(3) with { ObstacleConflicts = 1 };
        DimensionAnalysisReport.UpdateViewSection(document, "model — plan", DateTime.Today, 100, DimensionAnalysis.Analyze([Chain(1, [fact])]));
        string section = document.Sections[0].Value;
        Assert.Contains("Ряд солвера: макс.", section);
        Assert.Contains("текст × препятствие 1", section);
    }

    [Fact]
    public void MissingSolverPlacementKeepsActualSnapshotAndUnresolvedFlag()
    {
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(Label());
        LabelFact fact = LabelFact.FromLayout(snapshot, null, applied: true, collisions: 4);
        Assert.Equal(snapshot, fact.Placement);
        Assert.True(fact.Unresolved);
    }

    [Fact]
    public void FactsUsePositionsReturnedByRealSolverWithAdaptedMetrics()
    {
        LabelMetrics metrics = LabelLayoutConfig.CreateMetrics(0.1).WithVisibleTextWidth(new VisibleText(5, false));
        LayoutLabel[] labels = [.. Enumerable.Range(0, 3).Select(i => Label() with
        {
            Id = i, Sequence = i, Length = 0.05,
            Origin = new LabelPoint(i * 0.05, 0), DefaultPosition = new LabelPoint(i * 0.05, 0),
            Width = metrics.Width, Height = metrics.Height, BottomPad = metrics.BottomPad,
        })];
        LabelLayoutResult solved = LabelBatchLayout.ArrangeLabels(labels, [.. labels.Select(static _ => (IReadOnlyList<LabelQuad>)Array.Empty<LabelQuad>())]);
        Assert.Equal(0, solved.UnresolvedCount);
        LabelFact[] facts = [.. labels.Select((label, i) => LabelFact.FromLayout(LabelCandidates.CreateDefaultCandidate(label), solved.Placements[i], true, 0))];
        ChainVerdict verdict = Assert.Single(DimensionAnalysis.Analyze([Chain(1, facts)]));
        Assert.Equal(solved.Placements.Max(candidate => candidate!.Row), verdict.RowsUsed);
        Assert.Equal(0, verdict.Tight);
        Assert.All(facts, fact => Assert.Equal(RevitUtils.Helpers.UnitManager.FootToMm(metrics.Width), fact.WidthMm, 8));
    }

    [Fact]
    public void BandReportsOverlapSharedAxisAndGapShortfall()
    {
        ChainFact first = Chain(1, [Placed(3)]) with { FrontGapMm = 400 };
        ChainFact second = Chain(2, [Placed(3)]) with { FrontGapMm = 400 };

        BandFact band = Assert.Single(DimensionAnalysis.BuildBands(DimensionAnalysis.Analyze([first, second])));

        Assert.Equal("1", band.Room);
        Assert.Equal("H", band.Direction);
        Assert.Equal(2, band.Chains);
        Assert.Equal(2, band.MaxOverlap);
        Assert.Equal(1, band.Axes);
        Assert.Equal(1, band.SharedAxes);
        Assert.Equal(3, band.Rows);
        Assert.Equal(2, band.GapShortfall);
        Assert.Equal(400, band.MinGapMm);
    }

    [Fact]
    public void AppliedFactKeepsRejectedSlotBreakdown()
    {
        LayoutLabel label = Label();
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(label);
        LabelCandidate chosen = LabelCandidates.CreateColumnCandidate(label, snapshot, 3);
        LabelFact fact = LabelFact.FromLayout(snapshot, chosen, applied: true, collisions: 9, rejectedByObstacle: 4, rejectedByPlaced: 5);

        Assert.Equal(4, fact.RejectedByObstacle);
        Assert.Equal(5, fact.RejectedByPlaced);
    }

    [Fact]
    public void ReportShowsBottlenecksAndHypothesisEvidence()
    {
        var document = new CommonUtils.FileSystem.MarkdownDocument();
        LabelFact fact = Placed(3) with { RejectedByObstacle = 1, RejectedByPlaced = 3 };
        ChainFact first = Chain(1, [fact]) with { FrontGapMm = 400 };
        ChainFact second = Chain(2, [Placed(3)]) with { FrontGapMm = 400 };

        DimensionAnalysisReport.UpdateViewSection(document, "model — plan", DateTime.Today, 100, DimensionAnalysis.Analyze([first, second]));
        string section = document.Sections[0].Value;

        Assert.Contains("### Узкие места", section);
        Assert.Contains("### Проверка гипотез", section);
        Assert.Contains("H1. Не хватает поперечного зазора", section);
        Assert.Contains("H3. Параллельные цепочки не разведены по трекам", section);
        Assert.Contains("H5. План раскладки расходится с Apply", section);
        Assert.Contains("Дефицит зазора", section);
        Assert.Contains("подтверждается", section);
    }

    [Fact]
    public void OldSummaryHeuristicsAreNotReinterpretedAsSolverConflicts()
    {
        var document = new CommonUtils.FileSystem.MarkdownDocument();
        DimensionAnalysisReport.UpdateViewSection(document, "old | model", DateTime.Today, 100, DimensionAnalysis.Analyze([Chain(1, [Placed(0), Placed(0)])]));
        document.Preamble = document.Preamble.Replace("Неприменённых цепочек", "Рядов мало").Replace("Текст × препятствие", "Вынести");
        DimensionAnalysisReport.UpdateViewSection(document, "new model", DateTime.Today, 100, []);
        string oldRow = Assert.Single(document.Preamble.Split('\n'), line => line.StartsWith("| old", StringComparison.Ordinal));
        Assert.StartsWith("| old \\| model |", oldRow);
        Assert.EndsWith("| — | — | — |", oldRow.TrimEnd());
        Assert.DoesNotContain("**Цепочек с пересечениями текста / выносок:", document.Preamble);
    }
    [Fact]
    public void UnifiedConflictsCountCrossChainPairOnce()
    {
        ChainFact first = Chain(1, [Placed(0)]);
        ChainFact second = Chain(2, [Placed(0)]);

        Assert.Equal(1, DimensionAnalysis.CountLabelConflicts([first, second]));
        Assert.All(DimensionAnalysis.Analyze([first, second]), static verdict => Assert.Equal(1, verdict.FrameConflicts));
    }

    private static LayoutLabel Label() => new(0, 0, 0, 1, new LabelPoint(0, 0), new LabelPoint(0, 0), new LabelPoint(1, 0), new LabelPoint(0, 1), 2, 0.3, 0.04);
    private static LabelFact Placed(int row, double x = 0)
    {
        LayoutLabel label = Label() with { DefaultPosition = new LabelPoint(x, 0) };
        LabelCandidate snapshot = LabelCandidates.CreateDefaultCandidate(label);
        return LabelFact.FromLayout(snapshot, LabelCandidates.CreateColumnCandidate(label, snapshot, row), true, 0);
    }
    private static LabelFact Fact(LabelCandidate candidate) => new(candidate.Frame.HalfWidth * 2 * 304.8, candidate.Frame.HalfHeight * 2 * 304.8, false) { Placement = candidate };
    private static ChainFact Chain(long id, LabelFact[] labels) => new(id, false, 1, 0, 0,
        [new WitnessFact(0, -100, 100, 1, WitnessHost.Crossing), new WitnessFact(100, -100, 100, 2, WitnessHost.Crossing)],
        labels, 3000, "1", 10);
}
