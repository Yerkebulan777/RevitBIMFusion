using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

// ReferenceLedger решает по граням: дубль остаётся у победителя, у проигравшей его снимают, только если грань крайняя.
public sealed class LedgerSegmentationTests
{
    [Fact]
    public void InteriorDuplicateFacesBeatEdgeFacesAndAreLeftAlone()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000, 3000), Chain(1, 500, 1, 1000, 2000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal([0, 1, 2, 3], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.DoesNotContain(plan.Pieces, piece => piece.Chain == 1);
        Assert.Equal(2, plan.RemovedFaces);
    }

    [Fact]
    public void EdgeDuplicateShortensTheLoserOnly()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000), Chain(1, 500, 1, 0, 500)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal([1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 1).References);
        Assert.Equal(1, plan.RemovedFaces);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void ShorteningDownToSingleFaceRemovesEntireLine()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000), Chain(1, 500, 1, 0, 1000, 1500)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(2, plan.RemovedFaces);
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void ThreeFaceChainIsRemovedWhenBothEdgesLoseLeavingOneFace()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000), Chain(1, 500, 1, 0, 2000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(2, plan.RemovedFaces);
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void ChainWhoseEveryFaceRepeatsTheWinnerIsRemoved()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(2, plan.RemovedFaces);
    }

    [Fact]
    public void TwoFaceChainLosingOneDuplicateFaceRemovesEntireLine()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 500, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(1, plan.RemovedFaces);
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void ThreeFaceChainLosingOppositeEdgesAcrossRoundsRemovesEntireLine()
    {
        // Round 1: #0 [0, 1000, 2000] (score 1.0) loses edge 0 to #1 [0, 500] (score 2.0), leaving [1000, 2000].
        // Round 2: #0 [1000, 2000] loses opposite edge 2000 to #2 [1500, 2000] (score 2.0), leaving 1 face -> deleted.
        ChainFact[] chains =
        [
            Chain(0, 0, 0, 0, 1000, 2000),
            Chain(1, 500, 1, 0, 500),
            Chain(2, 1000, 1, 1500, 2000),
        ];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal([1, 2], plan.Pieces.Select(static piece => piece.Chain).OrderBy(static chain => chain));
        Assert.Equal(2, plan.RemovedFaces);
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void TwoFaceChainWinningOneFaceCannotLoseItsOtherFaceInSameRound()
    {
        // #1 [1000, 2500] (1.0), #0 [1000, 2000] (2.0), #2 [500, 2000] (3.0): face 1000 must stay on at least one piece.
        ChainFact[] chains =
        [
            Chain(0, 0, 1, 1000, 2000),
            Chain(1, 500, 0, 1000, 2500),
            Chain(2, 1000, 2, 500, 2000),
        ];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Contains(plan.Pieces, piece => piece.References.Any(index => Math.Abs(chains[piece.Chain].Witnesses[index].AlongMm - 1000) < 1));
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void TwoFaceChainWinningOneFaceCannotLoseItsOtherFaceInLaterRound()
    {
        // Round 1: #0 [1000, 2000, 3000] (2.0) wins 1000 from #1 [1000, 2500] (1.0) and loses 3000 to #3 [2500, 3000] (3.0).
        // Round 2: #0 [1000, 2000] (drops below avg) must not lose 2000 to #2 [500, 2000, 2200] (3.0), because 1000 was kept as winner from #1.
        ChainFact[] chains =
        [
            Chain(0, 0, 1, 1000, 2000, 3000),
            Chain(1, 500, 0, 1000, 2500),
            Chain(2, 1000, 2, 500, 2000, 2200),
            Chain(3, 1500, 2, 2500, 3000),
        ];
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(
            chains,
            pieces => ScorePieces(chains, pieces, (chain, refs, _) => chain == 0 && refs.Length < 3
                ? new DimLineScore(0.5, 0.5, 1000) { MeanDensity = 0 }
                : chains[chain].Score));
        Assert.Contains(plan.Pieces, piece => piece.Chain == 0 && piece.References.Any(index => Math.Abs(chains[0].Witnesses[index].AlongMm - 1000) < 1));
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void TwoFaceChainTieReachesQualityEvaluationWithoutFalseRollback()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 500)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, pieces => new PlanKey(pieces.Any(piece => piece.Chain == 0) ? 1 : 0, 0, 0, 0));
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.True(plan.QualityEvaluations > 0);
        Assert.Empty(plan.Issues);
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void RemovedFaceLeavesTheNeighbourMeasurementUncoveredWithoutRollback()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000, 2000), Chain(1, 500, 1, 0, 500)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal([1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.False(plan.Audit(chains).Measurements.MustRollback);
        Assert.True(new ReferenceLedger.SegmentPlan(plan.Pieces, [], 0).Audit(chains).Measurements.MustRollback);
    }

    [Fact]
    public void PerimeterHasNoPriorityOverRoomChain()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000) with { IsPerimeter = true }, Chain(1, 500, 1, 0, 1000)];
        Assert.Equal(1, Assert.Single(BuildSegments(chains).Pieces).Chain);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void HeavierFaceWeightKeepsItsChainWithoutQualityCompetition(int heavier)
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 1, 0, 1000)];
        int lighter = 1 - heavier;
        chains[lighter] = chains[lighter] with { Witnesses = [.. chains[lighter].Witnesses.Select(witness => witness with { Weight = BoundaryWeight.Auxiliary })] };
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, _ => throw new InvalidOperationException("Weight priority needs no result quality."));
        Assert.Equal(heavier, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(0, plan.QualityEvaluations);
    }

    [Fact]
    public void LineScoreDecidesWhenWeightsAreEqualWithoutQualityCompetition()
    {
        ChainFact[] chains = [Chain(0, 0, 0.2, 0, 1000), Chain(1, 500, 1, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, _ => throw new InvalidOperationException("Unequal line scores need no result quality."));
        Assert.Equal(1, Assert.Single(plan.Pieces).Chain);
        Assert.Equal(0, plan.QualityEvaluations);
    }

    // Ранги: 1 угол, 2 поперечная стена, 3 линия через грань, 4 конечная. Лучший ранг побеждает даже при худшем счёте линии.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    [InlineData(1, 4)]
    [InlineData(2, 3)]
    [InlineData(2, 4)]
    [InlineData(3, 4)]
    public void LowerFaceRankWinsOverBetterLineScore(int winnerRank, int loserRank)
    {
        foreach (int winner in new[] { 0, 1 })
        {
            ChainFact[] chains = [Chain(0, 0, 1, 0, 1000), Chain(1, 500, 1, 0, 1000)];
            chains[winner] = Ranked(chains[winner], winnerRank) with { Score = new DimLineScore(0.5, 0.5, 1000) { MeanDensity = 0.2 } };
            chains[1 - winner] = Ranked(chains[1 - winner], loserRank);
            ReferenceLedger.SegmentPlan plan = BuildSegments(chains, _ => throw new InvalidOperationException("Face rank needs no result quality."));
            Assert.Equal(winner, Assert.Single(plan.Pieces).Chain);
        }
    }

    [Fact]
    public void EqualPriorityIsDecidedByResultQuality()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains, pieces => new PlanKey(pieces.Any(piece => piece.Chain == 0) ? 0 : 1, 0, 0, 0));
        Assert.Equal(0, Assert.Single(plan.Pieces).Chain);
        Assert.True(plan.QualityEvaluations > 0);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void EqualPriorityAndQualityPickTheSamePhysicalChainInAnyOrder(int first, int second)
    {
        ChainFact[] source = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 1000)];
        ChainFact[] chains = [source[first], source[second]];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal(0, Assert.Single(plan.Pieces.Select(piece => chains[piece.Chain].DimensionId)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnknownScoreOrQualityKeepsBothChainsAndDiagnoses(bool unknownScore)
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, 500, 0, 0, 1000)];
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(chains,
            pieces => ScorePieces(chains, pieces, (chain, _, _) => unknownScore ? null : chains[chain].Score), _ => null);
        Assert.Equal(2, plan.Pieces.Length);
        Assert.Equal(0, plan.RemovedFaces);
        Assert.NotEmpty(plan.Issues);
    }

    [Fact]
    public void ShorteningThatWouldDropTheOtherFacesOfAShortLineIsVetoed()
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 100, 5000), Chain(1, 500, 1, 0, 60)];
        bool Discard(ReferenceLedger.LedgerPiece piece) => piece.Chain == 0 && piece.References.Length == 2;
        int scoreCalls = 0;
        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(chains,
            pieces =>
            {
                scoreCalls++;
                return ScorePieces(chains, pieces, (chain, _, _) => chains[chain].Score);
            }, _ => new PlanKey(0, 0, 0, 0), isDiscarded: Discard);
        Assert.Equal([0, 1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
        Assert.NotEmpty(plan.Issues);
        Assert.Equal(2, scoreCalls);
    }

    [Theory]
    [InlineData(0, 3000, 1)]
    [InlineData(0, 3000.0001, 2)]
    [InlineData(29.999, 500, 1)]
    [InlineData(30, 500, 1)]
    [InlineData(30.001, 500, 2)]
    public void DuplicatesRespectFaceToleranceAndNeighbourLimit(double shift, double perp, int retained)
    {
        ChainFact[] chains = [Chain(0, 0, 0, 0, 1000), Chain(1, perp, 1, shift, 1000 + shift)];
        Assert.Equal(retained, BuildSegments(chains).Pieces.Length);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(false, false, 2)]
    public void DuplicateFacesCompeteOnlyWhenChainsShareRoomOrHost(bool sharedRoom, bool sharedHost, int expectedPieces)
    {
        ChainFact first = Chain(0, 0, 0, 0, 1000) with { RoomIds = [1], ReferenceElementIds = [10] };
        ChainFact second = Chain(1, 500, 1, 0, 1000) with
        {
            RoomIds = [sharedRoom ? 1 : 2],
            ReferenceElementIds = [sharedHost ? 10 : 20],
        };
        Assert.Equal(expectedPieces, BuildSegments([first, second]).Pieces.Length);
    }

    [Fact]
    public void TryCalculateAverageScoreReturnsMeanOfScoredChains()
    {
        Assert.False(ReferenceLedger.TryCalculateAverageScore([], out double average, out bool spread));
        Assert.Equal(0, average);
        Assert.False(spread);

        ChainFact unscored = Chain(0, 0, 0, 0, 1000) with { Score = null };
        Assert.False(ReferenceLedger.TryCalculateAverageScore([unscored], out average, out spread));
        Assert.Equal(0, average);
        Assert.False(spread);

        ChainFact first = Chain(0, 0, 0, 0, 1000);
        ChainFact second = Chain(1, 500, 1, 0, 1000);
        ChainFact third = Chain(2, 1000, 2, 0, 1000);
        double expected = (first.Score!.Value.Total + second.Score!.Value.Total + third.Score!.Value.Total) / 3;
        Assert.True(ReferenceLedger.TryCalculateAverageScore([first, unscored, second, third], out average, out spread));
        Assert.Equal(expected, average, 9);
        Assert.True(spread);
    }

    [Fact]
    public void LinesAtOrAboveAverageScoreAreSkippedWhileBelowAverageLinesAreProcessed()
    {
        // Scores: #0 = 1.0 (< average 2.0), #1 = 2.0 (== average 2.0), #2 = 3.0 (> average 2.0).
        // #0 is below average and loses its duplicate faces to #2; #1 is at average and stays untouched in all rounds.
        ChainFact[] chains =
        [
            Chain(0, 0, 0, 0, 1000),
            Chain(1, 500, 1, 2000, 3000),
            Chain(2, 1000, 2, 0, 1000, 2000, 3000),
        ];

        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);

        Assert.Equal([1, 2], plan.Pieces.Select(static piece => piece.Chain).OrderBy(static chain => chain));
        Assert.Equal([0, 1], plan.Pieces.Single(static piece => piece.Chain == 1).References);
        Assert.Equal([0, 1, 2, 3], plan.Pieces.Single(static piece => piece.Chain == 2).References);
        Assert.Equal(2, plan.RemovedFaces);
    }

    [Fact]
    public void ChainShortenedBelowAverageInLaterRoundIsProcessedAgainstHigherScoringNeighbour()
    {
        // Round 1 scores: #0 = 1.0 (< average 5/3), #1 = 2.0 (>= average 5/3), #2 = 2.0 (>= average 5/3).
        // In round 1, #0 and #1 trim each other's shared edge faces (1000 on #1, 2000 on #0), leaving #1 at [2000, 3000].
        // Shortening #1 drops its recalculated score to 1.0 (< average 5/3), so round 2 processes #1 against #2 and removes [2000, 3000].
        ChainFact[] chains =
        [
            Chain(0, 0, 0, 0, 1000, 2000),
            Chain(1, 500, 1, 1000, 2000, 3000),
            Chain(2, 1000, 1, 2000, 3000, 4000),
        ];

        ReferenceLedger.SegmentPlan plan = ReferenceLedger.BuildSegments(
            chains,
            pieces => ScorePieces(chains, pieces, (chain, refs, _) => chain == 1 && refs.Length < 3
                ? new DimLineScore(0.5, 0.5, 1000) { MeanDensity = 0 }
                : chains[chain].Score));

        Assert.Equal([0, 2], plan.Pieces.Select(static piece => piece.Chain).OrderBy(static chain => chain));
        Assert.Equal([0, 1], plan.Pieces.Single(static piece => piece.Chain == 0).References);
        Assert.Equal([0, 1, 2], plan.Pieces.Single(static piece => piece.Chain == 2).References);
        Assert.Equal(4, plan.RemovedFaces);
    }

    [Fact]
    public void CornerEdgeFaceNextToUniqueMidLengthSegmentIsKept()
    {
        // Крайняя угловая грань #0@0 проиграла бы по счёту, но сегмент 2000 мм уникален (у соседа только 500), поэтому грань остаётся.
        ChainFact[] chains = [Ranked(Chain(0, 0, 0, 0, 2000, 4000), 1), Ranked(Chain(1, 500, 1, 0, 500), 1)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.Equal(0, plan.RemovedFaces);
        Assert.Equal([0, 1, 2], plan.Pieces.Single(piece => piece.Chain == 0).References);
    }

    [Fact]
    public void CornerEdgeFaceIsRemovedWhenNeighbourHasSimilarSegment()
    {
        // У соседа другой сегмент 500→2300 (1800 мм) в пределах 500 мм от 2000 — не уникален, обычное правило дублей.
        ChainFact[] chains = [Ranked(Chain(0, 0, 0, 0, 2000), 1), Ranked(Chain(1, 500, 1, 0, 500, 2300), 1)];
        ReferenceLedger.SegmentPlan plan = BuildSegments(chains);
        Assert.True(plan.RemovedFaces > 0);
    }

    [Fact]
    public void SimilarSegmentEndingOnNonConnectorFaceDoesNotMakeSegmentCommon()
    {
        // У соседа сегмент 500→2300 похож по длине и месту, но грань 2300 не Corner/Cross — это не размер между стенами, свой 2000 уникален.
        ChainFact neighbour = Ranked(Chain(1, 500, 1, 0, 500, 2300), 1);
        neighbour = neighbour with { Witnesses = [.. neighbour.Witnesses.Select((witness, i) => i == 2 ? witness with { IsCorner = false } : witness)] };
        ReferenceLedger.SegmentPlan plan = BuildSegments([Ranked(Chain(0, 0, 0, 0, 2000), 1), neighbour]);
        Assert.Equal([0, 1], plan.Pieces.Single(piece => piece.Chain == 0).References);
    }

    private static ReferenceLedger.SegmentPlan BuildSegments(ChainFact[] chains, Func<IReadOnlyList<ReferenceLedger.LedgerPiece>, PlanKey?>? evaluate = null) =>
        ReferenceLedger.BuildSegments(chains, pieces => ScorePieces(chains, pieces, (chain, _, _) => chains[chain].Score), evaluate ?? (_ => new PlanKey(0, 0, 0, 0)));

    private static DimLine?[] ScorePieces(ChainFact[] chains, IReadOnlyList<ReferenceLedger.LedgerPiece> pieces, Func<int, int[], IReadOnlyList<ReferenceLedger.LedgerPiece>, DimLineScore?> score) =>
        [.. pieces.Select(piece => new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 0, 0, [])
        {
            Score = score(piece.Chain, piece.References, pieces),
            ReferenceAlongFt = [.. piece.References.Select(index => chains[piece.Chain].Witnesses[index].AlongMm / 304.8)],
        })];

    // Элемент (Id 0 — «хост неизвестен», поэтому +1) — позиция, округлённая до 100 мм: тесты сдвигают одну и ту же грань на десятки мм вокруг круглой позиции.
    private static long SameElement(double alongMm) => (long)Math.Round(alongMm / 100) + 1;

    // Одна и та же стена (HostId 7) на обеих гранях: у поперечной стены обе грани измерены, у остальных — нет.
    private static ChainFact Ranked(ChainFact chain, int rank) => chain with
    {
        Witnesses = [.. chain.Witnesses.Select(witness => witness with
        {
            HostId = 7,
            Host = rank == 2 ? WitnessHost.Crossing : WitnessHost.Along,
            IsCorner = rank == 1,
            CrossesLine = rank == 3,
        })],
    };

    private static ChainFact Chain(int id, double perp, double center, params double[] positions) =>
        new(id, false, 1, 0, perp, [.. positions.Select(x => new WitnessFact(x, -100, 100, SameElement(x), WitnessHost.Along) { Weight = BoundaryWeight.Brickwork })],
            [], 3000, string.Empty, 0, Score: new DimLineScore(0.5, 0.5, 1000) { MeanDensity = center })
        { ShiftNormal = new LabelPoint(0, 1) };
}
