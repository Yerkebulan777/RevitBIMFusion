using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using CommonUtils.FileSystem;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionAnalysisTests
{
    // Общая стена вдоль X на Y = 0, толщина 200: грани проёма — perp −100…100.
    private const long CommonWall = 10;

    [Fact]
    public void OpeningAcrossCommonWallIsYieldedByDenserChain()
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
    public void DistantChainsOrOtherWallsAreNotDuplicates()
    {
        ChainFact near = Horizontal(1, -500, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact far = Horizontal(2, 9500, Labels(1, 500), Jamb(1000), Jamb(2000));
        ChainFact otherWall = Horizontal(3, 500, Labels(1, 500), Witness(1000, -100, 100, 99, WitnessHost.Along), Witness(2000, -100, 100, 99, WitnessHost.Along));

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
    public void SparserChainKeepsCommonOpeningWhateverRoomArea()
    {
        // Большое помещение (30 м², ρ 0,9) против малого (10 м², ρ 0,6): площадь не важна — малое, тексту там свободнее.
        ChainFact large = Horizontal(1, -500, Labels(4, 900), Jamb(0), Jamb(1000), Jamb(2000), Jamb(4000)) with { RoomAreaM2 = 30 };
        ChainFact small = Horizontal(2, 500, Labels(2, 900), Witness(500, 100, 3000, 5, WitnessHost.Crossing), Jamb(1000), Jamb(2000), Witness(4000, 100, 3000, 4, WitnessHost.Crossing)) with { RoomAreaM2 = 10 };

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([large, small]);

        Assert.True(Assert.Single(verdicts[0].Duplicates).Yields);
        Assert.False(Assert.Single(verdicts[1].Duplicates).Yields);
    }

    [Theory]
    [InlineData(0.9, 3000, 0.95, 400, true)] // оба влезают: ρ почти равны, зазор больше — первая
    [InlineData(1.2, 5000, 0.95, 400, false)] // влезает только вторая — она, зазор не важен
    public void KeepShareFavoursTextThatFitsThenMoreRoom(double density, int gapMm, double otherDensity, int otherGapMm, bool first)
        => Assert.Equal(first ? 1 : -1, Math.Sign(DimensionAnalysis.KeepShare(gapMm, density, otherGapMm, otherDensity)));

    [Fact]
    public void SharedWallCrossingBothLinesIsNotDuplicate()
    {
        ChainFact first = Horizontal(1, -500, Labels(1, 500),
            Witness(0, -3000, 3000, 1, WitnessHost.Crossing),
            Witness(1000, -3000, -100, 2, WitnessHost.Crossing));
        ChainFact second = Horizontal(2, 500, Labels(1, 500),
            Witness(0, -3000, 3000, 1, WitnessHost.Crossing),
            Witness(3000, 100, 3000, 5, WitnessHost.Crossing));

        Assert.Null(DimensionAnalysis.Duplicate(first, second));
    }

    [Fact]
    public void ElementCrossingLineKeepsFacesOutsideTheirProjectedExtent()
    {
        ChainFact[] chains = [.. OpeningPair().Select(chain => chain with
        {
            Witnesses = [.. chain.Witnesses.Select(witness => witness with { CrossesLine = true })],
        })];

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(chains);

        Assert.All(verdicts, verdict => Assert.Empty(verdict.Duplicates));
    }

    [Fact]
    public void SubsetChainYieldsEndpointsToPartnersInternalFaces()
    {
        // Грани внутренние у полной цепочки: короткая отдаёт ей оба торца.
        // Общие — короткие поперечные стенки 11 и 12 (perp −100…100), не через обе линии.
        ChainFact subset = Horizontal(1, -500, Labels(1, 900), Witness(1000, -100, 100, 11, WitnessHost.Crossing), Witness(2000, -100, 100, 12, WitnessHost.Crossing));
        ChainFact full = Horizontal(2, 500, Labels(3, 100),
            Witness(0, 100, 3000, 3, WitnessHost.Crossing),
            Witness(1000, -100, 100, 11, WitnessHost.Crossing),
            Witness(2000, -100, 100, 12, WitnessHost.Crossing),
            Witness(3000, 100, 3000, 4, WitnessHost.Crossing));

        List<ChainVerdict> verdicts = DimensionAnalysis.Analyze([subset, full]);

        ChainDuplicate duplicate = Assert.Single(verdicts[0].Duplicates);
        Assert.Equal(DuplicateKind.Full, duplicate.Kind);
        Assert.True(duplicate.Yields);
        Assert.StartsWith("убрать дубли: цепочка 2", DimensionAnalysis.Advice(verdicts[0])[0]);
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

        // Вертикальная на X = 2500: n = (−1, 0), perp = −X; вдоль — Y.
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

        DimensionAnalysisReport.Upsert(document, "house — L1", new DateTime(2026, 10, 1), 100, verdicts);
        DimensionAnalysisReport.Upsert(document, "house — L1", new DateTime(2026, 10, 2), 100, verdicts);
        DimensionAnalysisReport.Upsert(document, "office — L2", new DateTime(2026, 10, 2), 100, verdicts);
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

        DimensionAnalysisReport.Upsert(document, "house — L1", new DateTime(2026, 10, 1), 100, DimensionAnalysis.Analyze(chains));
        string section = document.Sections[0].Value;

        Assert.Contains("### Критично: текст не разложен", section);
        const string row = "| 1 | #17 | 1 | ∞ | 3.75 | 0.50 | 0.00 | 0.00 | 0.00 | 0.00 | 0.25 | 1.00 | 1.00 | 1.00 | 43 / 40 |";
        Assert.Single(section.Split('\n'), line => line.StartsWith(row, StringComparison.Ordinal));
        Assert.DoesNotContain("### Счёт проблемных линий", section);
    }

    // Маленькое помещение (плотный текст) и большое через общую стену с проёмом 1000…2000.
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
            Witness(3000, 100, 3000, 4, WitnessHost.Crossing)),
    ];

    private static ChainFact Horizontal(long id, double perpMm, LabelFact[] labels, params WitnessFact[] witnesses)
        => new(id, false, 1, 0, perpMm, witnesses, labels, 3000, "1", 10);

    private static WitnessFact Jamb(double alongMm) => Witness(alongMm, -100, 100, CommonWall, WitnessHost.Along);

    private static WitnessFact Witness(double alongMm, double perpMin, double perpMax, long host, WitnessHost kind)
        => new(alongMm, perpMin, perpMax, host, kind);

    private static LabelFact[] Labels(int count, double widthMm)
        => [.. Enumerable.Range(0, count).Select(_ => new LabelFact(widthMm, 250, false))];
}
