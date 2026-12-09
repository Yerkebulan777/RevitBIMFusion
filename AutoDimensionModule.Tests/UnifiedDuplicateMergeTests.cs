using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class UnifiedDuplicateMergeTests
{
    [Fact]
    public void PriorityOneMergesChainsWithDuplicateFaceInsteadOfRemoving()
    {
        DimensionRunContext context = CreateContext([]);
        // Two chains share face "B" at 1500 mm and can merge cleanly.
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"], [101, 102], BoundaryWeight.Brickwork);
        DimLine second = Chain(context, 12, 100, 1500, 3500, ["B", "C"], [102, 103], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
    }

    [Fact]
    public void PriorityThreeRemovesLowerWeightDuplicateFacesFirst()
    {
        DimensionRunContext context = CreateContext([]);
        // Chains are 2000 mm apart (> MergeMaxPerpMm = 1500 mm) so merge is rejected.
        // Chain 1 (Brickwork) and Chain 2 (Auxiliary) share host 202 at 1500 mm and host 101 at 0 mm.
        // Auxiliary face on Chain 2 (lower weight) must be removed first, leaving Chain 1 intact.
        DimLine winner = Chain(context, 11, 0, 0, 1500, ["A", "B"], [101, 202], BoundaryWeight.Brickwork);
        DimLine auxChain = Chain(context, 12, 2000, 0, 1500, ["A_aux", "B_aux"], [101, 202], BoundaryWeight.Auxiliary);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, auxChain], []), faces => faces.All(static f => f.Weight == BoundaryWeight.Auxiliary));

        DimLine kept = Assert.Single(result.Rooms);
        Assert.Equal(winner.TraceId, kept.TraceId);
        Assert.Equal(["A", "B"], kept.ReferenceKeys);
    }

    [Fact]
    public void PriorityTwoKeepsUniqueConnectorSegmentWhenMergeIsRejected()
    {
        DimensionRunContext context = CreateContext([]);
        // Two comparable chains 2000 mm apart (cannot merge).
        // Second chain has a unique Corner->Corner segment of 2000 mm (within LedgerConnectorMinMm=1500..LedgerConnectorMaxMm=3000)
        // at the end ("B2" -> "C2"), while "A2" -> "B2" is 3500 mm (>= 3000 mm, not a connector).
        // So "A2" is removed (trimming second to ["B2", "C2"]), while "C2" is kept!
        DimLine first = Chain(context, 11, 0, [0, 5500], ["A1", "C1"], [101, 102], BoundaryWeight.RoomHole) with
        {
            CornerFaceReferences = ["A1", "C1"],
        };
        DimLine second = Chain(context, 12, 2000, [0, 3500, 5500], ["A2", "B2", "C2"], [101, 202, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2", "C2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        Assert.Equal(2, result.Rooms.Count);
        DimLine trimmedSecond = Assert.Single(result.Rooms, line => line.ReferenceKeys.Contains("B2"));
        Assert.Equal(["B2", "C2"], trimmedSecond.ReferenceKeys);
    }

    [Fact]
    public void MergeChecksFacesInForwardFaceRankOrder()
    {
        DimensionRunContext context = CreateContext([]);
        // Selected line (11) has lowest score, with Corner at 0 ("A") and End at 1500 ("B").
        // Candidate 12 coincides at Corner ("A", 0 mm), candidate 13 coincides at End ("B", 1500 mm).
        // Even though candidate 13 is closer in offset (50 mm vs 100 mm), Corner ("A") is checked before End ("B"),
        // so line 11 must merge with candidate 12 first.
        DimLine selected = Chain(context, 11, 0, 0, 1500, ["A", "B"], [101, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A"],
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 1),
        };
        DimLine cornerPartner = Chain(context, 12, 100, -2000, 0, ["C", "A"], [103, 101], BoundaryWeight.Brickwork);
        DimLine endPartner = Chain(context, 13, 50, 1500, 3500, ["B", "D"], [102, 104], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([selected, cornerPartner, endPartner], []), _ => false);

        Assert.Contains(result.Rooms, line => line.ReferenceKeys.Contains("C") && line.ReferenceKeys.Contains("B"));
    }

    [Fact]
    public void DuplicateRemovalChecksFacesInReverseFaceRankOrder()
    {
        DimensionRunContext context = CreateContext([]);
        // Chains are 2000 mm apart (cannot merge).
        // Aux chain (10, lowest score) loses "B_aux" to "B2" on loser (12), marking "B2" in keptAsWinner.
        // Loser (12) has Corner at 0 ("A2") and End at 3000 ("C2"), both duplicates of winner (11).
        // Reverse FaceRank order checks End ("C2") before Corner ("A2"), removing "C2" first;
        // then "A2" cannot be removed because "B2" is protected by keptAsWinner on a 2-witness chain,
        // so ["A2", "B2"] survives (whereas forward FaceRank order would remove "A2" and leave ["B2", "C2"]).
        DimLine aux = Chain(context, 10, 4000, [1500, 2500], ["B_aux", "Z_aux"], [202, 203], BoundaryWeight.Auxiliary) with
        {
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 1),
        };
        DimLine winner = Chain(context, 11, 0, [0, 1500, 3000], ["A1", "X1", "C1"], [101, 102, 103], BoundaryWeight.RoomHole);
        DimLine loser = Chain(context, 12, 2000, [0, 1500, 3000], ["A2", "B2", "C2"], [101, 202, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(
            context,
            new RunLines([aux, winner, loser], []),
            faces => faces.All(static f => f.Weight == BoundaryWeight.Auxiliary));

        DimLine trimmed = Assert.Single(result.Rooms, line => line.ReferenceKeys.Contains("B2"));
        Assert.Equal(["A2", "B2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void LinesAboveAverageAndMinimumOneAreNotProcessed()
    {
        DimensionRunContext context = CreateContext([]);
        // Low-score chain (11, score = -2) brings the average below highWinner (12) and highLoser (13),
        // which both have score = 5 (> average and > 1). Even though highLoser (13) would lose to highWinner (12)
        // on weight, it is not processed because its score is above both the average and minimum = 1.
        DimLine low = Chain(context, 11, 5000, [0, 1000], ["L1", "L2"], [301, 302], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine highWinner = Chain(context, 12, 0, [0, 1500], ["H1", "H2"], [101, 102], BoundaryWeight.RoomHole) with
        {
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine highLoser = Chain(context, 13, 2000, [0, 1500], ["H1_b", "H2_b"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([low, highWinner, highLoser], []), _ => false);

        Assert.Equal(3, result.Rooms.Count);
    }

    [Fact]
    public void UnscoredLineIsScoredBeforeSelection()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = null,
        };
        DimLine second = Chain(context, 12, 100, 1500, 3500, ["B", "C"], [102, 103], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.NotNull(joined.Score);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
    }

    [Fact]
    public void TiedDuplicateFaceIsKeptAndLogged()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        // Two comparable chains 2000 mm apart (merge rejected by near witnesses X1/X2 at 500 mm),
        // with equal weight, FaceRank, score, and shift normal.
        DimLine first = Chain(context, 11, 0, [0, 500, 1500], ["A1", "X1", "B1"], [101, 102, 103], BoundaryWeight.Brickwork);
        DimLine second = Chain(context, 12, 2000, [0, 500, 1500], ["A2", "X2", "B2"], [101, 102, 103], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        Assert.Equal(2, result.Rooms.Count);
        Assert.Contains(DimLineJournal.Lines, line => line.Contains("kept on #") && line.Contains("tie with #"));
    }

    [Fact]
    public void InteriorDuplicateFaceIsRemoved()
    {
        DimensionRunContext context = CreateContext([]);
        // Loser (12) has interior duplicate "X2" (host 102 at 500 mm), which must be removed without splitting the chain.
        DimLine winner = Chain(context, 11, 0, [0, 500, 1500], ["A1", "X1", "B1"], [101, 102, 201], BoundaryWeight.RoomHole);
        DimLine loser = Chain(context, 12, 2000, [-500, 500, 1500], ["D", "X2", "B2"], [301, 102, 202], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine trimmed = Assert.Single(result.Rooms, line => line.ReferenceKeys.Contains("D"));
        Assert.Equal(["D", "B2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void GridTrialKeepsSourceKeysInWitnessOrderWithoutAddingToRemovalHistory()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine line = Chain(context, 11, 0, [0, 500, 1500], ["A", "B", "C"], [101, 102, 103], BoundaryWeight.RoomHole) with
        {
            RemovedReferenceKeys = ["earlier"],
            ReferenceMiss = new Dictionary<long, string> { [404] = "unavailable" },
        };
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(
            context, RunLines.FromLines([line]));
        DimensionPlacementRequest original = Assert.Single(requests);
        using Line originalGeometry = original.Line;
        ChainFact baseline = Assert.Single(facts);

        DimensionPlacementRequest trial = DimensionChainRequests.PrepareGridRemovalRequest(context, original, baseline, [1, 2], [])!.Value;
        using Line trialGeometry = trial.Line;
        ChainFact fact = DimensionChainRequests.CreateChainFact(context, trial, 0);

        Assert.Equal(["B", "C"], trial.Source.ReferenceKeys);
        Assert.Equal(trial.Source.ReferenceKeys, fact.Witnesses.Select(witness => witness.ReferenceKey));
        Assert.Equal(["earlier"], trial.Source.RemovedReferenceKeys);
        Assert.Equal("unavailable", trial.Source.ReferenceMiss[404]);
        Assert.Equal(line.Weight, trial.Source.Weight);
        Assert.Equal(Mm(400), trial.Source.AlongMin, precision: 9);
        Assert.Equal(["A", "B", "C"], line.ReferenceKeys);
    }

    [Fact]
    public void TrimThatWouldShortenLineBelowMinimumAndLoseUniqueFacesIsRefused()
    {
        DimensionRunContext context = CreateContext([]);
        // Losing "C2" would leave a 160 mm line whose faces "A2" and "B2" repeat nowhere else.
        DimLine winner = Chain(context, 11, 0, [1000, 2000], ["W1", "C1"], [201, 102], BoundaryWeight.RoomHole);
        DimLine loser = Chain(context, 12, 2000, [0, 60, 2000], ["A2", "B2", "C2"], [301, 302, 102], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        Assert.Equal(2, result.Rooms.Count);
        Assert.Contains(result.Rooms, line => line.ReferenceKeys.SequenceEqual(["A2", "B2", "C2"]));
    }

    [Fact]
    public void LineShortenedBelowMinimumWithOnlyRepeatedFacesIsDropped()
    {
        DimensionRunContext context = CreateContext([]);
        // "C2" loses to the corner face "C1". The 250 mm rest repeats on the winner, so the trim is accepted and the rest is dropped.
        // The winner scores above the average and the minimum, so only the loser is processed.
        DimLine winner = Chain(context, 11, 0, [0, 150, 2000], ["A1", "B1", "C1"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["C1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 150, 2000], ["A2", "B2", "C2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        Assert.Equal(winner.TraceId, Assert.Single(result.Rooms).TraceId);
    }

    [Fact]
    public void AuxiliaryOnlyLineWithUniqueMeasurementsIsDroppedWithoutRollingBack()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine room = Chain(context, 11, 0, [0, 1500], ["A", "B"], [101, 102], BoundaryWeight.Brickwork);
        DimLine auxPerimeter = Chain(context, 1, 5000, [0, 3000, 6000], ["P1", "P2", "P3"], [501, 502, 503], BoundaryWeight.Auxiliary) with
        {
            Rooms = [],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(
            context,
            new RunLines([room], [auxPerimeter]),
            faces => faces.All(static f => f.Weight == BoundaryWeight.Auxiliary));

        Assert.Empty(result.Perimeter);
        Assert.Equal(room.TraceId, Assert.Single(result.Rooms).TraceId);
    }

    [Fact]
    public void ShortenedLineDroppedBelowMinimumAcrossSeparateWinnersDoesNotRollBack()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        DimLine winnerA = Chain(context, 11, 0, [0, 2000], ["A1", "C1"], [101, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["C1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine winnerB = Chain(context, 12, 4000, [-500, 150], ["X1", "B1"], [105, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 13, 2000, [0, 150, 2000], ["A2", "B2", "C2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winnerA, winnerB, loser], []), _ => false);

        Assert.Equal([winnerA.TraceId, winnerB.TraceId], result.Rooms.Select(static line => line.TraceId));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("dropped: shortened line below minimum length"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SimilarNeighbourSegmentCancelsConnectorProtectionOnlyBetweenConnectorFaces(bool similarEndsOnCorner, bool connectorKept)
    {
        DimensionRunContext context = CreateContext([]);
        // "B2".."C2" is a 2000 mm connector segment; the third chain has 1700 mm at almost the same place.
        DimLine first = Chain(context, 11, 0, [0, 5500], ["A1", "C1"], [101, 102], BoundaryWeight.RoomHole) with
        {
            CornerFaceReferences = ["A1", "C1"],
        };
        DimLine second = Chain(context, 12, 2000, [0, 3500, 5500], ["A2", "B2", "C2"], [101, 202, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2", "C2"],
        };
        DimLine third = Chain(context, 13, 4000, [3200, 4900], ["E1", "E2"], [401, 402], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = similarEndsOnCorner ? ["E1", "E2"] : ["E1"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second, third], []), _ => false);

        Assert.Equal(connectorKept, result.Rooms.Any(line => line.ReferenceKeys.Contains("C2")));
    }

    [Fact]
    public void FaceRankBeatsBetterLineScore()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine corner = Chain(context, 11, 0, 0, 1500, ["A1", "B1"], [101, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1"],
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 1),
        };
        DimLine end = Chain(context, 12, 2000, 0, 1500, ["A2", "B2"], [101, 102], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([corner, end], []), _ => false);

        Assert.Equal(corner.TraceId, Assert.Single(result.Rooms).TraceId);
    }

    [Fact]
    public void DifferentPriorityWeightsWithSameHostAreDuplicates()
    {
        var roomHoleSameHost = new FaceDuplicates.Owner(101, BoundaryWeight.RoomHole);
        var brickworkSameHost = new FaceDuplicates.Owner(101, BoundaryWeight.Brickwork);
        var brickworkOtherHost = new FaceDuplicates.Owner(202, BoundaryWeight.Brickwork);

        Assert.True(FaceDuplicateRule.IsDuplicate(roomHoleSameHost, brickworkSameHost, 10));
        Assert.False(FaceDuplicateRule.IsDuplicate(roomHoleSameHost, brickworkOtherHost, 10));
    }

    [Fact]
    public void MergeSkippedLogsPlainNearMissAndSummarizesFarGaps()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        DimLine winner = Chain(context, 11, 0, 0, 1500, ["A1", "B1"], [101, 102], BoundaryWeight.RoomHole) with
        {
            Rooms = [new RoomRef(new ElementId(101), 100)],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine near = Chain(context, 12, 2000, 0, 1500, ["A2", "B2"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Rooms = [new RoomRef(new ElementId(102), 100)],
        };
        DimLine far = Chain(context, 13, 5000, 0, 1500, ["A3", "B3"], [101, 102], BoundaryWeight.Auxiliary) with
        {
            Rooms = [new RoomRef(new ElementId(103), 100)],
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 2),
        };

        _ = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, near, far], []), _ => false);

        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("merge skipped: perp 2000>1500", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("merge skipped: far gap x", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("StayReason", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("perp 5000>1500", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateRemovalAtMaxEndTriesOuterFaceBeforeInnerFaceOfSameWall()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine aux = Chain(context, 10, 4000, [0, 1000], ["A_aux", "Z_aux"], [301, 302], BoundaryWeight.Auxiliary) with
        {
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 1),
        };
        DimLine winner = Chain(context, 11, 0, [7155, 7275, 9000], ["B1", "C1", "D1"], [102, 102, 401], BoundaryWeight.RoomHole) with
        {
            CornerFaceReferences = ["B1", "C1"],
        };
        DimLine loser = Chain(context, 12, 2000, [0, 7155, 7275], ["A2", "B2", "C2"], [301, 102, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2", "C2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(
            context,
            new RunLines([aux, winner, loser], []),
            faces => faces.All(static f => f.Weight == BoundaryWeight.Auxiliary));

        DimLine trimmed = Assert.Single(result.Rooms, line => line.ReferenceKeys.Contains("A2"));
        Assert.Equal(["A2", "B2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void InnerFaceOfKeptEdgeWallIsNotRemovedWhenOuterFaceStays()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine winner = Chain(context, 11, 0, [0, 7155, 9000], ["W0", "B1", "W1"], [401, 102, 402], BoundaryWeight.RoomHole);
        DimLine loser = Chain(context, 12, 2000, [0, 7155, 7275], ["A2", "B2", "C2"], [101, 102, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2", "C2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine kept = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["A2", "B2", "C2"], kept.ReferenceKeys);
    }

    [Fact]
    public void InnerFaceOfCoplanarEdgeWallIsNotRemovedWhenOuterLayerStays()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine winner = Chain(context, 11, 0, [-500, 250, 2250], ["W0", "I1", "W1"], [401, 102, 402], BoundaryWeight.RoomHole);
        DimLine loser = Chain(
            context,
            12,
            2000,
            [0, 250, 2250],
            ["O2", "I2", "E2"],
            [201, 102, 103],
            BoundaryWeight.Brickwork,
            weights: [BoundaryWeight.Auxiliary, BoundaryWeight.Auxiliary, BoundaryWeight.Brickwork],
            thicknessMm: [100, 250, 120]);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine kept = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["O2", "I2", "E2"], kept.ReferenceKeys);
    }

    private static DimensionRunContext CreateContext(IReadOnlyList<PlanWallAxes.Axis> own)
    {
        DimLineContext scoring = Context(new DimensionReferenceCounter(), own: own);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        return new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
    }

    private static DimLine Chain(
        DimensionRunContext context,
        int wall,
        double offset,
        double start,
        double end,
        string[] keys,
        long[] hosts,
        BoundaryWeight weight)
        => Chain(context, wall, offset, [start, end], keys, hosts, weight);

    private static DimLine Chain(
        DimensionRunContext context,
        int wall,
        double offset,
        double[] along,
        string[] keys,
        long[] hosts,
        BoundaryWeight weight,
        BoundaryWeight[]? weights = null,
        double[]? thicknessMm = null)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            long host = hosts[i];
            context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(host)), [new XYZ(Mm(along[i]), 0, 0)], host, WitnessHost.Crossing)
            {
                StableKey = keys[i],
                Weight = weights?[i] ?? weight,
                ThicknessMm = thicknessMm?[i] ?? 0,
            });
        }

        return Line(wall, offset) with
        {
            TraceId = wall,
            AlongMin = Mm(along[0]),
            AlongMax = Mm(along[^1]),
            Weight = weight,
            ReferenceKeys = [.. keys],
            ReferenceAlongFt = [.. along.Select(Mm)],
            ReferenceOwners = [.. Enumerable.Range(0, keys.Length).Select(i => new FaceDuplicates.Owner(hosts[i], weights?[i] ?? weight))],
            ReferenceFaces = [.. Enumerable.Range(0, keys.Length).Select(i => new FaceKey(hosts[i], Mm(along[i]), 0, 0))],
            Score = new DimLineScore(-1, -1, 50),
        };
    }
}
