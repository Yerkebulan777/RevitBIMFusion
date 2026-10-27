using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionAnalysisTests
{
    private const long CommonWall = 10;

    [Fact]
    public void OpeningAcrossCommonWallIsYieldedByLowerLineScore()
    {
        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(OpeningPair());

        Assert.Equal(new ChainDuplicate(2, false, 2, DuplicateKind.Opening, Yields: true), Assert.Single(verdicts[0].Duplicates));
        Assert.False(Assert.Single(verdicts[1].Duplicates).Yields);
    }

    [Fact]
    public void RoomChainYieldsFacadeOpeningToPerimeterEvenWhenSparser()
    {
        ChainFact room = Horizontal(1, 500, Labels(1, 100), Jamb(1000), Jamb(2000), Witness(3000, 100, 3000, 3, WitnessHost.Crossing));
        ChainFact perimeter = Horizontal(2, -1500, Labels(4, 900), Jamb(0), Jamb(1000), Jamb(2000), Jamb(4000)) with { IsPerimeter = true, RoomCount = 0, Weight = BoundaryWeight.Insulation };

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([room, perimeter]);

        Assert.True(Assert.Single(verdicts[0].Duplicates).Yields);
        Assert.False(Assert.Single(verdicts[1].Duplicates).Yields);
    }

    [Fact]
    public void DistantChainsOrFacesThirtyMillimetresAlongAreNotDuplicates()
    {
        ChainFact near = Horizontal(1, -500, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact far = Horizontal(2, 9500, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact otherWall = Horizontal(3, 500, Labels(1, 500), Witness(1030, -100, 100, 99, WitnessHost.Along), Witness(2030, -100, 100, 99, WitnessHost.Along));

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([near, far, otherWall]);

        Assert.All(verdicts, static verdict => Assert.Empty(verdict.Duplicates));
    }

    [Fact]
    public void DuplicateBeyondNeighbourThresholdIsReportedAsDiagnostic()
    {
        ChainFact first = Horizontal(1, 0, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact second = Horizontal(2, 4000, Labels(1, 500), Jamb(1000), Jamb(2000));

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([first, second]);

        Assert.All(verdicts, static verdict => Assert.Empty(verdict.Duplicates));
        DuplicateCauseFact diagnostic = Assert.Single(verdicts[0].DiagnosticDuplicates);
        Assert.Equal(DuplicateCause.NotNeighbour, diagnostic.Cause);
        Assert.Equal(DuplicateKind.Opening, diagnostic.Kind);
        Assert.InRange(diagnostic.PerpMm, 3999, 4001);
    }

    [Fact]
    public void HigherLineScoreKeepsCommonOpeningWhateverRoomArea()
    {
        ChainFact large = Horizontal(1, -500, Labels(4, 900), Jamb(0), Jamb(1000), Jamb(2000), Jamb(4000)) with { RoomAreaM2 = 30 };
        ChainFact small = Horizontal(2, 500, Labels(2, 900), Witness(500, 100, 3000, 5, WitnessHost.Crossing), Jamb(1000), Jamb(2000), Witness(4000, 100, 3000, 4, WitnessHost.Crossing)) with { RoomAreaM2 = 10 };

        small = small with { Score = small.Score!.Value with { TextMargin = 0.25 } };
        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([large, small]);

        Assert.True(Assert.Single(verdicts[0].Duplicates).Yields);
        Assert.False(Assert.Single(verdicts[1].Duplicates).Yields);
    }

    [Fact]
    public void AssignedInsulationFaceIsReportedAsAwaitingOwnerRatherThanProtected()
    {
        ChainFact[] chains = OpeningPair();
        chains[0] = chains[0] with { Weight = BoundaryWeight.Insulation, RoomCount = 0 };
        ChainVerdict verdict = DimensionAnalysis.Analyze(chains)[0];
        Assert.True(Assert.Single(verdict.Duplicates).Yields);
        Assert.Equal(DuplicateCause.OwnerNotLanded, Assert.Single(verdict.DiagnosticDuplicates).Cause);
    }

    [Fact]
    public void SharedWallCrossingBothLinesIsDuplicate()
    {
        ChainFact first = Horizontal(1, -500, Labels(1, 500),
            Witness(0, -3000, 3000, 1, WitnessHost.Crossing),
            Witness(1000, -3000, -100, 2, WitnessHost.Crossing));
        ChainFact second = Horizontal(2, 500, Labels(1, 500),
            Witness(0, -3000, 3000, 1, WitnessHost.Crossing),
            Witness(3000, 100, 3000, 5, WitnessHost.Crossing));

        Assert.Equal((1, DuplicateKind.Partial), DimensionAnalysis.FindDuplicateWitnesses(first, second));
    }

    [Fact]
    public void FacesOfElementsCrossingLinesAreStillDuplicates()
    {
        ChainFact[] chains = [.. OpeningPair().Select(chain => chain with
        {
            Witnesses = [.. chain.Witnesses.Select(witness => witness with { CrossesLine = true })],
        })];

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(chains);

        Assert.All(verdicts, verdict => Assert.NotEmpty(verdict.Duplicates));
    }

    [Fact]
    public void CoveredLowerScoreChainYieldsEndpointsToPartner()
    {
        ChainFact subset = Horizontal(1, -500, Labels(1, 900), Witness(1000, -100, 100, 11, WitnessHost.Crossing), Witness(2000, -100, 100, 12, WitnessHost.Crossing));
        ChainFact full = Horizontal(2, 500, Labels(3, 100),
            Witness(0, 100, 3000, 3, WitnessHost.Crossing),
            Witness(1000, -100, 100, 11, WitnessHost.Crossing),
            Witness(2000, -100, 100, 12, WitnessHost.Crossing),
            Witness(3000, 100, 3000, 4, WitnessHost.Crossing));

        full = full with { Score = full.Score!.Value with { TextMargin = 0.25 } };
        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([subset, full]);

        ChainDuplicate duplicate = Assert.Single(verdicts[0].Duplicates);
        Assert.Equal(DuplicateKind.Full, duplicate.Kind);
        Assert.True(duplicate.Yields);
        Assert.StartsWith("убрать дубли: цепочка 2", DimensionAnalysis.BuildRecommendations(verdicts[0])[0]);
        Assert.False(Assert.Single(verdicts[1].Duplicates).Yields);
    }

    [Fact]
    public void CountsDimensionAndWitnessCrossings()
    {
        ChainFact outer = Horizontal(1, 0, Labels(2, 500),
            Witness(0, -3000, -1000, 1, WitnessHost.Crossing),
            Witness(2000, -3000, -1000, 2, WitnessHost.Crossing),
            Witness(4000, -3000, -1000, 3, WitnessHost.Crossing));
        ChainFact inner = Horizontal(2, -500, Labels(1, 500),
            Witness(1000, -3000, -1000, 4, WitnessHost.Crossing),
            Witness(3000, -3000, -1000, 5, WitnessHost.Crossing));

        ChainFact vertical = new(3, false, 0, 1, -2500,
            [Witness(-1000, -3000, -2600, 6, WitnessHost.Crossing), Witness(1000, -3000, -2600, 7, WitnessHost.Crossing)],
            Labels(1, 500), 3000, "2", 10);

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([outer, inner, vertical]);

        Assert.Equal(0, verdicts[0].WitnessCrossings);
        Assert.Equal(1, verdicts[1].WitnessCrossings);
        Assert.Equal(2, verdicts[2].DimensionCrossings);
    }

    [Fact]
    public void ReportKeepsOneSummaryRowPerSectionAndSumsInstruction()
    {
        var document = new MarkdownDocument();
        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(OpeningPair());

        DimensionAnalysisReport.UpdateViewSection(document, "house — L1", new DateTime(2026, 10, 1), 100, verdicts);
        DimensionAnalysisReport.UpdateViewSection(document, "house — L1", new DateTime(2026, 10, 2), 100, verdicts);
        DimensionAnalysisReport.UpdateViewSection(document, "office — L2", new DateTime(2026, 10, 2), 100, verdicts);
        MarkdownDocument reloaded = MarkdownDocument.Parse(document.ToString());

        Assert.Equal(["house — L1", "office — L2"], reloaded.Sections.Select(static section => section.Key));
        string[] rows = [.. reloaded.Preamble.Split('\n').Where(static line => line.StartsWith("| house", StringComparison.Ordinal) || line.StartsWith("| office", StringComparison.Ordinal))];
        Assert.Equal(2, rows.Length);
        Assert.Contains("2026-10-02", rows[0]);
        Assert.Contains("1. **Дубли привязок: 2 (проём 2", reloaded.Preamble);
        Assert.Contains("1. **Дубли привязок: 1 (проём 1, полных 0, частичных 0)** → [A].", reloaded.Sections[0].Value);
        Assert.Contains("Размеры: 1.", reloaded.Sections[0].Value);
    }

    [Fact]
    public void ReportListsUnresolvedChainAsCriticalWithLineScoreAndCollisions()
    {
        var document = new MarkdownDocument();
        ChainFact[] chains = OpeningPair();
        chains[0] = chains[0] with
        {
            TraceId = 17,
            Score = new DimLineScore(0.5, 0.25, 1, double.PositiveInfinity),
            Labels = [new LabelFact(2000, 250, true, 40), new LabelFact(500, 250, false, 3)],
        };
        chains[1] = chains[1] with { Labels = [new LabelFact(500, 250, false, 15)] };

        DimensionAnalysisReport.UpdateViewSection(document, "house — L1", new DateTime(2026, 10, 1), 100, DimensionAnalysis.Analyze(chains));
        string section = document.Sections[0].Value;

        Assert.Contains("### Критично: текст не разложен", section);
        const string row = "| 1 | #17 | 1 | ∞ | 3.75 | 0.50 | 0.00 | 0.00 | 0.00 | 0.00 | 0.00 | 0.25 | 1.00 | 1.00 | 1.00 | 43 / 40 |";
        Assert.Single(section.Split('\n'), line => line.StartsWith(row, StringComparison.Ordinal));
        Assert.DoesNotContain("### Счёт проблемных линий", section);
    }

    private static ChainFact[] OpeningPair() =>
    [
        Horizontal(1, -500, Labels(3, 2000),
            Witness(0, -3000, -100, 1, WitnessHost.Crossing),
            Jamb(1000),
            Jamb(2000),
            Witness(4000, -3000, -100, 2, WitnessHost.Crossing)),
        Horizontal(2, 500, Labels(3, 500),
            Witness(500, 100, 3000, 3, WitnessHost.Crossing),
            Jamb(1000),
            Jamb(2000),
            Witness(3000, 100, 3000, 4, WitnessHost.Crossing)) with
        { Score = new DimLineScore(1, 0.5, 0.5, 1000) { TextMargin = 0.25 } },
    ];

    private static ChainFact Horizontal(long id, double perpMm, LabelFact[] labels, params WitnessFact[] witnesses)
        => new(id, false, 1, 0, perpMm, witnesses, labels, 3000, "1", 10,
            Score: DimLineScore.Calculate(3000, null, 0.5, DimensionReferenceDensity.MeasureSpacing([.. witnesses.Select(static witness => witness.AlongMm)])));

    private static WitnessFact Jamb(double alongMm) => Witness(alongMm, -100, 100, CommonWall, WitnessHost.Along);

    private static WitnessFact Witness(double alongMm, double perpMin, double perpMax, long host, WitnessHost kind)
        => new(alongMm, perpMin, perpMax, host, kind);

    private static LabelFact[] Labels(int count, double widthMm)
        => [.. Enumerable.Range(0, count).Select(_ => new LabelFact(widthMm, 250, false))];
}
