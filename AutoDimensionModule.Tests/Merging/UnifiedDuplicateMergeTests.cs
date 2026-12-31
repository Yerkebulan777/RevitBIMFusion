using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class UnifiedDuplicateMergeTests
{
    [Fact]
    public void NestedChainIsDroppedBeforeMergeWithOriginalLongChainIntact()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine longer = Chain(context, 359, 0, [0, 1000, 2000, 3000],
            ["A", "B", "C", "D"], [101, 102, 103, 104], BoundaryWeight.Brickwork);
        DimLine shorter = Chain(context, 338, 100, [1000, 2000],
            ["b", "c"], [102, 103], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([shorter, longer], []), _ => false);

        DimLine retained = Assert.Single(result.Rooms);
        Assert.Equal(longer.TraceId, retained.TraceId);
        Assert.Equal(longer.ReferenceKeys, retained.ReferenceKeys);
        Assert.Equal(longer.PerpOffset, retained.PerpOffset);
    }

    [Theory]
    [InlineData(-0.51, true)]
    [InlineData(-0.50, true)]
    [InlineData(-0.49, true)]
    [InlineData(0, true)]
    [InlineData(0.1, false)]
    public void NestedChainAcrossTwoWallsKeepsOpeningAndBothWallThicknessesOnLongerLine(double total, bool reverseInput)
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        DimLine shorter = Chain(context, 338, 1624, [3330, 3450, 4875, 5675, 7050, 7170],
            ["a", "b", "c", "d", "e", "f"], [1, 1, 2, 2, 3, 3], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
            CrossingFaceReferences = ["a", "b", "e", "f"],
        };
        // References can arrive out of order. The opening and wall faces must still match geometrically.
        DimLine longer = Chain(context, 359, 1724, [2675, 3330, 7050, 4875, 5675, 3450, 7170, 8575],
            ["L", "A", "E", "C", "D", "B", "F", "R"], [2, 1, 3, 2, 2, 1, 3, 2], BoundaryWeight.Brickwork) with
        {
            CrossingFaceReferences = ["A", "B", "E", "F"],
            Score = new DimLineScore(-1, 0, DimLineScore.BestStepMm) { MeanDensity = -1, Mass = total },
        };

        List<DimLine> input = reverseInput ? [shorter, longer] : [longer, shorter];
        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines(input, []), _ => false);

        DimLine retained = Assert.Single(result.Rooms);
        Assert.Equal(longer.ReferenceKeys, retained.ReferenceKeys);
        Assert.Equal(total / 9, retained.Score!.Value.Total, 8);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void FullyDuplicatedSingleSpanYieldsToLongerChainThroughWall(bool withThickness, bool higherShortScore)
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        var high = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 };
        var low = new DimLineScore(-1, -1, 50);
        DimLine shorter = Chain(context, 320, 0,
            withThickness ? [27250, 27370, 29425] : [27370, 29425],
            withThickness ? ["A", "B", "C"] : ["B", "C"],
            withThickness ? [101, 101, 103] : [101, 103], BoundaryWeight.Auxiliary) with
        {
            CornerFaceReferences = ["A", "B", "C"],
            Score = higherShortScore ? high : low,
        };
        DimLine longer = Chain(context, 345, 1146, [25850, 27250, 27370, 29425],
            ["L", "X", "Y", "R"], [102, 101, 101, 103], BoundaryWeight.Brickwork) with
        {
            CrossingFaceReferences = ["X", "Y"],
            Score = higherShortScore ? new DimLineScore(0, 0, DimLineScore.BestStepMm) { MeanDensity = -1 } : high,
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([shorter, longer], []), _ => false);

        Assert.Equal(longer.ReferenceKeys, Assert.Single(result.Rooms).ReferenceKeys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NestedThicknessKeepsLongerChainWithOrWithoutCrossing(bool crosses)
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        DimLine winner = Chain(context, 320, 0, [27250, 27370], ["A", "B"], [101, 101], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A", "B"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine line = Chain(context, 345, 2000, [25850, 27250, 27370, 28700],
            ["L", "X", "Y", "R"], [102, 101, 101, 103], BoundaryWeight.Brickwork) with
        {
            CrossingFaceReferences = crosses ? ["X", "Y"] : [],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, line], []), _ => false);

        DimLine retained = Assert.Single(result.Rooms);
        string[] expected = ["L", "X", "Y", "R"];
        Assert.Equal(expected, retained.ReferenceKeys);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void NearestDuplicatePairMergesBeforeTheWeakestLineChoosesItsPartner(bool reverseInput, bool distinctKeys)
    {
        // Keep the score gate out of this test of partner ordering.
        using var scores = new PairMinScoreScope(lineMin: -100);
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        DimLine far = Chain(context, 11, 800, [0, 600], ["A", "B"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 2),
        };
        DimLine middle = Chain(context, 12, 100, [0, 600], distinctKeys ? ["A2", "B2"] : ["A", "B"], [101, 102], BoundaryWeight.Brickwork);
        DimLine near = Chain(context, 13, 0, [0, 600], ["A", "B"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 1),
        };
        List<DimLine> lines = reverseInput ? [near, middle, far] : [far, middle, near];

        UnifiedDuplicateMerge.Resolve(context, RunLines.FromLines(lines), _ => false);

        string first = DimLineJournal.Lines.First(row => row.Contains("->#", StringComparison.Ordinal)
            || row.Contains("removed from #", StringComparison.Ordinal));
        string expectedPair = reverseInput ? "#13+#12->" : "#12+#13->";
        Assert.Contains(expectedPair, first, StringComparison.Ordinal);
    }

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
    public void HighScoringChainsCanMergeDespiteLowScoringNeighbour()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine low = Chain(context, 11, 5000, 0, 1000, ["L1", "L2"], [301, 302], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50),
        };
        var high = new DimLineScore(1, 1, 500);
        DimLine first = Chain(context, 12, 0, 0, 1500, ["A", "B"], [101, 102], BoundaryWeight.Brickwork) with { Score = high };
        DimLine second = Chain(context, 13, 100, 1500, 3500, ["B", "C"], [102, 103], BoundaryWeight.Brickwork) with { Score = high };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([low, first, second], []), _ => false);

        DimLine joined = Assert.Single(result.Rooms, line => line.TraceId != low.TraceId);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
    }

    [Fact]
    public void HighScoringDuplicateLosesToCornerFaces()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        DimLine low = Chain(context, 11, 5000, [0, 1000], ["L1", "L2"], [301, 302], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine highWinner = Chain(context, 12, 0, [0, 1500], ["H1", "H2"], [101, 102], BoundaryWeight.RoomHole) with
        {
            CornerFaceReferences = ["H1", "H2"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine highLoser = Chain(context, 13, 2000, [0, 1500], ["H1_b", "H2_b"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([low, highWinner, highLoser], []), _ => false);

        Assert.Contains(result.Rooms, line => line.TraceId == highWinner.TraceId);
        Assert.DoesNotContain(result.Rooms, line => line.TraceId == highLoser.TraceId);
    }

    [Fact]
    public void ComparableChainsRequireOverlapFiveHundredOrFullShortLengthAndRoomOrElementForThreeMeters()
    {
        // Overlap 500 mm passes; 499 mm fails for long lines.
        ChainFact baseFact = Fact(1, 0, 0, 2000, [101, 102], roomIds: [1]);
        ChainFact overlap500 = Fact(2, 1000, 1500, 3500, [201, 202], roomIds: [2]);
        ChainFact overlap499 = Fact(3, 1000, 1501, 3500, [201, 202], roomIds: [2]);
        Assert.True(FaceKeepRules.AreComparableChains(baseFact, overlap500));
        Assert.False(FaceKeepRules.AreComparableChains(baseFact, overlap499));

        // Short line < 500 mm (350 mm) is comparable when overlapped along its full length.
        ChainFact shortLine = Fact(4, 1000, 500, 850, [201, 202], roomIds: [2]);
        Assert.True(FaceKeepRules.AreComparableChains(baseFact, shortLine));

        // Across 3000 mm requires shared room OR shared ElementId; 1500 mm without either.
        ChainFact farNoShare = Fact(5, 2000, 0, 2000, [201, 202], roomIds: [2]);
        ChainFact farSharedRoom = Fact(6, 3000, 0, 2000, [201, 202], roomIds: [1]);
        ChainFact farSharedElement = Fact(7, 3000, 0, 2000, [101, 202], roomIds: [2]);
        ChainFact tooFarShared = Fact(8, 3001, 0, 2000, [101, 202], roomIds: [1]);
        Assert.False(FaceKeepRules.AreComparableChains(baseFact, farNoShare));
        Assert.True(FaceKeepRules.AreComparableChains(baseFact, farSharedRoom));
        Assert.True(FaceKeepRules.AreComparableChains(baseFact, farSharedElement));
        Assert.False(FaceKeepRules.AreComparableChains(baseFact, tooFarShared));
    }

    [Fact]
    public void DuplicateRuleChecksSameHostUpToThreeMetersAndDifferentHostGeometricUpToFifteenHundredRegardlessOfWeight()
    {
        Assert.True(FaceDuplicateRule.IsFaceDuplicate(101, 101, 30, 3000));
        Assert.False(FaceDuplicateRule.IsFaceDuplicate(101, 101, 31, 3000));
        Assert.False(FaceDuplicateRule.IsFaceDuplicate(101, 101, 10, 3001));

        Assert.True(FaceDuplicateRule.IsFaceDuplicate(101, 202, 50, 1500));
        Assert.False(FaceDuplicateRule.IsFaceDuplicate(101, 202, 51, 1500));
        Assert.False(FaceDuplicateRule.IsFaceDuplicate(101, 202, 10, 1501));
    }

    [Fact]
    public void ElementWeightDoesNotOverrideCombinedFaceRankAndLineScore()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        // auxChain has weight Auxiliary (would have lost under old weight-first rule),
        // but higher DimLineScore.Total (+3 vs -1) and Corner faces, so Brickwork loser loses instead.
        DimLine auxWinner = Chain(context, 11, 0, 0, 1500, ["A1", "B1"], [101, 102], BoundaryWeight.Auxiliary) with
        {
            CornerFaceReferences = ["A1", "B1"],
            Score = new DimLineScore(1, 1, 500),
        };
        DimLine brickLoser = Chain(context, 12, 2000, 0, 1500, ["A2", "B2"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50),
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([auxWinner, brickLoser], []), _ => false);

        DimLine kept = Assert.Single(result.Rooms);
        Assert.Equal(auxWinner.TraceId, kept.TraceId);
    }

    [Fact]
    public void CrossOutscoresWallEndAndEqualPrioritiesUseShiftScore()
    {
        ChainFact f1 = new(1, false, 1, 0, 0,
            [
                new WitnessFact(0, -10, 10, 101, WitnessHost.Crossing) { IsCorner = true },
                new WitnessFact(500, -10, 10, 102, WitnessHost.Along),
                new WitnessFact(1000, -10, 10, 103, WitnessHost.Crossing),
                new WitnessFact(1200, -10, 10, 103, WitnessHost.Crossing),
                new WitnessFact(1500, -10, 10, 104, WitnessHost.Crossing) { CrossesLine = true },
                new WitnessFact(2000, -10, 10, 105, WitnessHost.Crossing),
            ],
            3000, 1, new DimLineScore(0, 0, 50))
        {
            ShiftScore = 1,
        };
        ChainFact f2 = new(2, false, 1, 0, 0,
            [
                new WitnessFact(500, -10, 10, 102, WitnessHost.Crossing),
                new WitnessFact(700, -10, 10, 102, WitnessHost.Crossing),
                new WitnessFact(1500, -10, 10, 104, WitnessHost.Crossing),
                new WitnessFact(2000, -10, 10, 105, WitnessHost.Crossing),
            ],
            3000, 2, new DimLineScore(0, 0, 50))
        {
            ShiftScore = 0,
        };

        Assert.Equal(FaceKeepRules.FaceRank.Corner, FaceKeepRules.FacePriority(f1, 0));
        Assert.Equal(FaceKeepRules.FaceRank.WallEnd, FaceKeepRules.FacePriority(f1, 1));
        Assert.Equal(FaceKeepRules.FaceRank.Cross, FaceKeepRules.FacePriority(f1, 2));
        Assert.Equal(FaceKeepRules.FaceRank.Inner, FaceKeepRules.FacePriority(f1, 4));
        Assert.Equal(FaceKeepRules.FaceRank.End, FaceKeepRules.FacePriority(f1, 5));

        var comparison = FaceKeepRules.CompareWitnessPriority(f1, 1, f2, 0);
        Assert.Equal(FaceKeepRules.ComparisonBasis.Score, comparison.Basis);
        Assert.Equal(-1, comparison.Result);
        Assert.Equal(FaceKeepRules.FaceRank.WallEnd, comparison.First.Rank);
        Assert.Equal(FaceKeepRules.FaceRank.Cross, comparison.Second.Rank);
        Assert.Equal(f1.Score!.Value.Total, comparison.First.Score, 8);
        Assert.Equal(f2.Score!.Value.Total + 0.5 / 9, comparison.Second.Score, 8);
        // CrossesLine is merged into Inner (-0.5) and ties with non-crossing Inner (-0.5), falling back to ShiftScore.
        Assert.Equal(1, FaceKeepRules.CompareWitnessPriority(f1, 4, f2, 2).Result);

        // Exact tie with DimLineScoreTieShare == 0 must still fall back to ShiftScore.
        double savedTieShare = DimensionThresholds.DimLineScoreTieShare;
        try
        {
            DimensionThresholds.DimLineScoreTieShare = 0;
            var tie = FaceKeepRules.CompareWitnessPriority(f1, 4, f2, 2);
            Assert.Equal(FaceKeepRules.ComparisonBasis.Shift, tie.Basis);
            Assert.Equal(1, tie.Result);
        }
        finally
        {
            DimensionThresholds.DimLineScoreTieShare = savedTieShare;
        }
    }

    [Theory]
    [InlineData(200, 1)]
    [InlineData(450, 1)]
    [InlineData(-725, 0)]
    [InlineData(1125, 0)]
    [InlineData(1800, -1)]
    [InlineData(5000, -1)]
    public void WitnessDistanceUsesNearestFaceEdge(double axisMm, double expected)
    {
        WitnessFact face = new(0, 100, 300, 101, WitnessHost.Along) { Weight = BoundaryWeight.Brickwork };
        DimLineScore score = new(0, 0, 50);
        ChainFact chain = new(1, false, 1, 0, axisMm, [face], 3000, Score: score);
        Assert.Equal(score.Total + expected / 9, FaceKeepRules.WitnessScore(chain, 0).Score, 8);
    }

    [Fact]
    public void HeavierElementWinsAtEqualRankDistanceAndLineScore()
    {
        WitnessFact face = new(0, -10, 10, 101, WitnessHost.Along) { Weight = BoundaryWeight.Brickwork };
        ChainFact chain = new(1, false, 1, 0, 0, [face], 3000, Score: new DimLineScore(0, 0, 50));
        ChainFact heavier = chain with { Witnesses = [face with { Weight = BoundaryWeight.Insulation }] };
        Assert.Equal(1, FaceKeepRules.CompareWitnessPriority(heavier, 0, chain, 0).Result);
    }

    [Fact]
    public void SegmentMismatchKeepsFacesEvenWhenEndpointPositionsMatch()
    {
        DimensionRunContext context = CreateContext([]);
        // Line A: 0, 1000, 3000 (segments 1000 and 2000).
        // Line B: 0, 1500, 3000 (segments 1500 and 1500).
        // Even though faces at 0 and 3000 match by host/position, no segment matches within +-50 mm,
        // so neither face is removed.
        DimLine winner = Chain(context, 11, 0, [0, 1500, 3000], ["A1", "M1", "B1"], [101, 201, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "M1", "B1"],
            Score = new DimLineScore(1, 1, 500),
        };
        DimLine loser = Chain(context, 12, 2000, [0, 1000, 3000], ["A2", "M2", "B2"], [101, 301, 102], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        Assert.Equal(2, result.Rooms.Count);
        DimLine keptLoser = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["A2", "M2", "B2"], keptLoser.ReferenceKeys);
    }

    [Fact]
    public void MultipleShortSegmentsMatchingOneNeighbourSegmentAreRemovedIncludingIntermediateFaces()
    {
        DimensionRunContext context = CreateContext([]);
        // Winner has segment 0..1000 (1000 mm) and 1000..3000 (2000 mm).
        // Loser has 0..300..700..1000 (three segments <= 500 mm totaling 1000 mm) plus 1000..3000 (unique? No, 1000..3000 also matches 1000..3000!).
        // Keep loser's 3000..5000 unique segment so loser survives with [D, E] after removing 0, 300, 700, 1000.
        DimLine winner = Chain(context, 11, 0, [0, 1000, 3000], ["A1", "D1", "E1"], [101, 104, 105], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "D1", "E1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 350, 700, 1000, 5000], ["A2", "B2", "C2", "D2", "F2"], [101, 201, 202, 104, 301], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine trimmed = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["D2", "F2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void MultiSegmentGroupWithFirstSubSegmentOverFiveHundredMmIsNotMatched()
    {
        DimensionRunContext context = CreateContext([]);
        // Winner has one segment 0..1000.
        // Loser has [0, 600, 1000, 3000]: first sub-segment 0..600 > 500 mm, so 0..1000 is NOT a <= 500 mm group match.
        DimLine winner = Chain(context, 11, 0, [0, 1000], ["A1", "D1"], [101, 104], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "D1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 600, 1000, 3000], ["A2", "B2", "D2", "F2"], [101, 201, 104, 301], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine keptLoser = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["A2", "B2", "D2", "F2"], keptLoser.ReferenceKeys);
    }

    [Fact]
    public void AdjacentCrossOrEndFaceOfMatchedElementIsRemovedToo()
    {
        DimensionRunContext context = CreateContext([]);
        // Segment 120..1500 matches winner's 120..1500; both faces of host 101 (0 and 120) are removed, leaving [B2, X2].
        DimLine winner = Chain(context, 11, 0, [120, 1500, 3000], ["A1", "B1", "W1"], [101, 102, 401], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1", "W1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 120, 1500, 3500], ["A2_t", "A2", "B2", "X2"], [101, 101, 102, 201], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["B2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine trimmed = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["B2", "X2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void UniqueConnectorSegmentFromFifteenHundredMmWithNoUpperCapIsKeptWhenNoCleanCoverExists()
    {
        DimensionRunContext context = CreateContext([]);
        // Segment B2..C2 is 3500 mm (>= 1500 mm, above the old 3000 mm cap) with Corner faces;
        // first ends at 4000 mm so 2000..5500 is uncovered and stays protected.
        DimLine first = Chain(context, 11, 0, [0, 2000, 4000], ["A1", "B1", "X1"], [101, 202, 301], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1", "X1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine second = Chain(context, 12, 2000, [0, 2000, 5500], ["A2", "B2", "C2"], [101, 202, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2", "C2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        DimLine keptSecond = Assert.Single(result.Rooms, line => line.TraceId == second.TraceId);
        Assert.Equal(["B2", "C2"], keptSecond.ReferenceKeys);
    }

    [Theory]
    [InlineData(false, false, false)] // Clean cover with >= 500 mm segments on one side cancels connector protection -> C2 removed
    [InlineData(true, false, true)]   // Covering chain has a < 500 mm segment -> connector remains unique and kept
    [InlineData(false, true, false)]  // After trimming, the remaining connector is fully nested.
    public void UniqueConnectorProtectionRespectsCoveringSegmentSizeAndBothSides(bool hasShortCoverSegment, bool bothSides, bool connectorKept)
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        // Winner has segment 0..2000 matching loser's 0..2000, and 2000..4000 (or 2000..2400..4000 if short segment).
        // Loser has 0..2000 (matched) and 2000..4000 (Corner..Corner, 2000 mm connector).
        double[] winnerAlong = hasShortCoverSegment ? [0, 2000, 2400, 4000] : [0, 2000, 4000];
        string[] winnerKeys = hasShortCoverSegment ? ["A1", "B1", "S1", "C1"] : ["A1", "B1", "C1"];
        long[] winnerHosts = hasShortCoverSegment ? [101, 102, 201, 103] : [101, 102, 103];
        DimLine winner = Chain(context, 11, 0, winnerAlong, winnerKeys, winnerHosts, BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1", "C1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        if (bothSides)
        {
            // Place witness B1 below y=0 (PerpMax < 0) and C1 above y=0 (PerpMin > 0).
            context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(102)), [new XYZ(Mm(2000), Mm(-200), 0), new XYZ(Mm(2000), Mm(-50), 0)], 102, WitnessHost.Crossing)
            {
                StableKey = "B1",
                Weight = BoundaryWeight.Brickwork,
            });
            context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(103)), [new XYZ(Mm(4000), Mm(50), 0), new XYZ(Mm(4000), Mm(200), 0)], 103, WitnessHost.Crossing)
            {
                StableKey = "C1",
                Weight = BoundaryWeight.Brickwork,
            });
        }

        DimLine loser = Chain(context, 12, 2000, [0, 2000, 4000], ["A2", "B2", "C2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["B2", "C2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        Assert.Equal(connectorKept, result.Rooms.Any(line => line.ReferenceKeys.Contains("C2")));
    }

    [Fact]
    public void LineWithOnlyShortSegmentsUpToThreeHundredMmRemainingAfterTrimIsDroppedImmediately()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        // Loser has [0, 250, 2000]. 250..2000 matches winner's 250..2000, so 2000 is removed first (End),
        // leaving [0, 250] (only a 250 mm <= 300 mm segment) -> entire loser line is dropped immediately without rollback.
        DimLine winner = Chain(context, 11, 0, [250, 2000, 3000], ["B1", "C1", "D1"], [102, 103, 104], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["B1", "C1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 250, 2000], ["A2", "B2", "C2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2", "B2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        Assert.Equal(winner.TraceId, Assert.Single(result.Rooms).TraceId);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("only segments <= 300 mm left", StringComparison.Ordinal));
    }

    [Fact]
    public void AdjacentDuplicateSegmentsAreRemovedTogether()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        DimLine winner = Chain(context, 11, 0, [0, 600, 1200], ["A1", "B1", "C1"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1", "C1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 600, 1200], ["A2", "B2", "C2"], [101, 102, 103], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        Assert.Single(result.Rooms);
        string firstRemoval = DimLineJournal.Lines.Single(static line => line.Contains("removed from #12", StringComparison.Ordinal));
        Assert.Contains("101@0", firstRemoval, StringComparison.Ordinal);
        Assert.Contains("102@600", firstRemoval, StringComparison.Ordinal);
        Assert.Contains("103@1200", firstRemoval, StringComparison.Ordinal);
    }

    [Fact]
    public void CutEndsAtOppositeFaceWhenItAnchorsAProtectedConnector()
    {
        DimensionRunContext context = CreateContext([]);
        // The opposite face at 1620 anchors the uncovered connector to 4000.
        DimLine winner = Chain(context, 11, 0, [0, 1500, 3500], ["A1", "B1", "X1"], [101, 102, 201], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1", "X1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 1500, 1620, 4000], ["A2", "B2", "B2_t", "Z2"], [101, 102, 102, 301], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine trimmed = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["B2_t", "Z2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void ProtectedMatchedFaceDoesNotCascadeRemovalToAdjacentThicknessFace()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        // Loser has [0 (101, Corner), 1500 (102, Cross), 1620 (102, Cross), 3500 (201, Corner)].
        // Segment 0..1500 matches winner's 0..1500, while 1620..3500 (1880 mm, Corner) is unique (winner ends at 2500).
        // 1620 is protected by unique connector 1620..3500, and 1500 is NOT removed unless... wait:
        // make 1500..3500 protected on 1500? No: here 0..1500 matches, 0 is End/Corner, 1500 is NOT protected, 1620 IS protected!
        // What if 1500 IS protected (e.g. unique 1500..3500? No, 1500 and 1620 are adjacent so 1500..1620 is 120 mm; put 1620 at 1620, 1500 at 1500, and 0..1500 is unique)?
        // Loser: [0 (101, Corner), 1500 (102, Cross), 1620 (102, Cross), 3000 (201)].
        // Winner: [1620 (102), 3000 (201), 4500 (301)] -> matches 1620..3000!
        // Segment 0..1500 is 1500 mm with Corner and NOT covered by winner -> 1500 is protected by unique connector 0..1500.
        // Wait: 1620..3000 IS matched, so 1620 loses to winner and IS removable, while 1500 stays!
        // Now reverse it to test protected matched face NOT cascading to adj:
        // Loser: [-1500 (301, Corner), 0 (101, Cross), 120 (101, Cross), 1500 (102, Corner)].
        // Winner: [0 (101), 1500 (102)]? No, 0..1500 is 1500 mm. If winner has [-1500 (301), 0 (101)] (1500 mm, matches -1500..0),
        // and 120..1500 is unique (1380 < 1500, make it 120..2000 = 1880 mm with Corner at 2000):
        //Wait: 0 is protected if 0..2000? No, 0..120 is 120 mm! So make 0 be at 120, 120 at 0!
        // Wait: if 0 (101) is matched with winner [-1500..0], and 0 is ALSO the end of unique -1500..0 (winner only covers -1500..0 if winner ends at -1000? If winner covers -1500..0, 0 is not protected).
        // Make loser [0 (101, Cross), 120 (101, Cross), 2000 (102, Corner)], winner [0 (101), 2000 (102)]? No, make winner [0 (101), 1000 (201)] so 0..1000 matches?
        // Simplest: loser [0 (301, Corner), 1500 (101, Cross), 1620 (101, Cross), 2100 (102)] where 1620..2100 matches winner [1620, 2100] (480 mm),
        // wait: here 1620 IS matched and removable, 1500 is protected by 0..1500.
        // For matched face protected: loser [0 (301, Corner), 1500 (101, Cross), 1620 (101, Cross)], winner [0 (301), 1500 (101)] with 2 witnesses on winner on both sides of its line!
        // Then 0..1500 matches 0..1500 (so 1500 is matched!), BUT 0..1500 is unique on loser (because winner has witnesses on both sides of its line!), so 1500 is PROTECTED,
        // and therefore adjacent 1620 (host 101) MUST NOT be removed!
        DimLine winner = Chain(context, 11, 0, [0, 1500], ["A1", "B1"], [301, 101], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "B1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(301)), [new XYZ(0, Mm(-200), 0), new XYZ(0, Mm(-50), 0)], 301, WitnessHost.Crossing)
        {
            StableKey = "A1",
            Weight = BoundaryWeight.Brickwork,
        });
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(101)), [new XYZ(Mm(1500), Mm(50), 0), new XYZ(Mm(1500), Mm(200), 0)], 101, WitnessHost.Crossing)
        {
            StableKey = "B1",
            Weight = BoundaryWeight.Brickwork,
        });

        DimLine loser = Chain(context, 12, 2000, [0, 1500, 1620], ["A2", "B2", "B2_t"], [301, 101, 101], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A2"],
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine keptLoser = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["A2", "B2", "B2_t"], keptLoser.ReferenceKeys);
    }

    [Fact]
    public void MultiShortGroupRemovesIntermediateFacesEvenWhenPostTrimOverlapDropsBelowFiveHundred()
    {
        DimensionRunContext context = CreateContext([]);
        // Winner ends at 900 mm: [0, 900].
        // Loser has [0, 450, 900, 5000]. After End 0 is removed on pass 1, remaining overlap with winner is 450 mm (< 500 mm),
        // yet carried intermediate face 450 and matched host 900 must still be removed (leaving [900, 5000] after 450, or [5000] if 900 removed? Wait: 900..5000 is unique, so 900 stays and [900, 5000] remains!).
        DimLine winner = Chain(context, 11, 0, [0, 900], ["A1", "D1"], [101, 104], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A1", "D1"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine loser = Chain(context, 12, 2000, [0, 450, 900, 5000], ["A2", "B2", "D2", "F2"], [101, 201, 104, 301], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine trimmed = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["D2", "F2"], trimmed.ReferenceKeys);
    }

    [Fact]
    public void CarriedIntermediateFaceComparesAgainstMatchedSegmentWitnessNotUnrelatedCorner()
    {
        DimensionRunContext context = CreateContext([]);
        // Winner and loser both have DimLineScore = 2.
        // Winner has [0 (End), 900 (End), 4000 (Corner, unrelated!)].
        // Loser has [0 (End), 450 (Inner), 900 (Inner), 5000 (End)].
        // Winner's segment 0..900 has End (-1) at both ends, while loser's 450 and 900 are Inner (-0.5),
        // so 450 must NOT lose to winner's unrelated Corner at 4000!
        DimLine winner = Chain(context, 11, 0, [0, 900, 4000], ["A1", "D1", "U1"], [101, 104, 501], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["U1"],
            Score = new DimLineScore(1, 0, 500),
        };
        DimLine loser = Chain(context, 12, 2000, [0, 450, 900, 5000], ["A2", "B2", "D2", "F2"], [101, 201, 104, 301], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(1, 0, 500),
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        DimLine trimmed = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Contains("B2", trimmed.ReferenceKeys);
    }

    [Fact]
    public void CollectDuplicateSegmentMatchesHandlesNullScoreOnOtherChain()
    {
        ChainFact line = Fact(1, 0, 0, 1000, [101, 104]);
        ChainFact other = new(2, false, 1, 0, 1000,
            [
                new WitnessFact(0, 950, 1050, 101, WitnessHost.Crossing),
                new WitnessFact(1000, 950, 1050, 104, WitnessHost.Crossing),
            ],
            3000, 2, Score: null);

        List<FaceKeepRules.SegmentMatch> matches = FaceKeepRules.CollectDuplicateSegmentMatches(line, [0, 1], other, [0, 1]);

        Assert.Single(matches);
    }

    [Fact]
    public void AntiParallelChainsWorkAcrossFaceSelectionComparabilityDuplicatesAndUniqueConnector()
    {
        // line1: Dx=+1, PerpMm=0, witnesses at Along 0..2000 (world X = 0..2000, Y = 0).
        // line2: Dx=-1, PerpMm=-2000 (world Y = 2000), witnesses at Along -2000..0 (world X = 2000..0).
        ChainFact line1 = new(1, false, 1, 0, 0,
            [
                new WitnessFact(0, -50, 50, 101, WitnessHost.Crossing) { IsCorner = true },
                new WitnessFact(2000, -50, 50, 102, WitnessHost.Crossing) { IsCorner = true },
            ],
            3000, 1, new DimLineScore(0, 0, 50))
        {
            RoomIds = [1],
            ElementIds = [101, 102],
        };
        ChainFact line2 = new(2, false, -1, 0, -2000,
            [
                new WitnessFact(-2000, -2050, -1950, 102, WitnessHost.Crossing),
                new WitnessFact(0, -2050, -1950, 101, WitnessHost.Crossing),
            ],
            3000, 2, new DimLineScore(1, 1, 500))
        {
            RoomIds = [1],
            ElementIds = [101, 102],
        };

        Assert.True(FaceKeepRules.AreComparableChains(line1, line2));
        Assert.Equal(1, FaceKeepRules.FindDuplicateWitnessIndex(line1, 0, line2));
        Assert.Equal(0, FaceKeepRules.FindDuplicateWitnessIndex(line1, 1, line2));
        Assert.Equal(new FaceKeepRules.SegmentMatch(0, 1, 1, 0), Assert.Single(FaceKeepRules.CollectDuplicateSegmentMatches(line1, [0, 1], line2, [0, 1])));
        Assert.False(FaceKeepRules.IsUniqueConnectorSegment([line1, line2], 0, 0, 1));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void TrimsBothSegmentFacesAndOnlyTheSameHostAtTheNewEnd(bool reverse, bool sameHost)
    {
        // Inspect the cut before the winner can merge with the remaining chain.
        using var scores = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        double[] positions = reverse ? [0, 600, 1200, 1325, 3380] : [0, 2055, 2180, 2780, 3380];
        double[] span = reverse ? [1325, 3380, 4380] : [-1000, 0, 2055];
        var winner = Chain(context, 11, 0, span, reverse ? ["B", "A", "X"] : ["X", "A", "B"],
            reverse ? [102, 101, 106] : [106, 101, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["A", "B"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        long host = sameHost ? 102 : 103;
        var loser = Chain(context, 12, 2000, positions,
            reverse ? ["e", "d", "c", "b", "a"] : ["a", "b", "c", "d", "e"],
            reverse ? [105, 104, host, 102, 101] : [101, 102, host, 104, 105], BoundaryWeight.Brickwork)
            with { CornerFaceReferences = ["c"] };

        var result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        var trimmed = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        double expectedLengthMm = sameHost ? 600 : 1200;
        Assert.Equal(Mm(expectedLengthMm + DimensionChainRequests.TrimTailMm), trimmed.AlongMax - trimmed.AlongMin, 6);
        Assert.Equal(sameHost ? new[] { "d", "e" } : ["c", "d", "e"], trimmed.ReferenceKeys.OrderBy(key => key));
    }

    [Fact]
    public void RemovingAnInteriorDuplicateKeepsBothEnds()
    {
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimensionRunContext context = CreateContext([]);
        var winner = Chain(context, 11, 0, [600, 2655, 4255], ["A", "B", "X"], [102, 103, 105], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(1, 1, 500),
        };
        var loser = Chain(context, 12, 2000, [0, 600, 2655, 3255], ["left", "a", "b", "right"],
            [101, 102, 103, 104], BoundaryWeight.Brickwork);

        var result = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, loser], []), _ => false);

        var retained = Assert.Single(result.Rooms, line => line.TraceId == loser.TraceId);
        Assert.Equal(["left", "right"], retained.ReferenceKeys);
        Assert.Equal(loser.AlongMin, retained.AlongMin);
        Assert.Equal(loser.AlongMax, retained.AlongMax);
    }

    [Fact]
    public void OneToManyShortSegmentsOnOtherChainMatchEndpoints()
    {
        ChainFact line = Fact(1, 0, 0, 900, [101, 104]);
        ChainFact other = new(2, false, 1, 0, 1000,
            [
                new WitnessFact(0, 950, 1050, 101, WitnessHost.Crossing),
                new WitnessFact(450, 950, 1050, 201, WitnessHost.Crossing),
                new WitnessFact(900, 950, 1050, 104, WitnessHost.Crossing),
            ],
            3000, 2, new DimLineScore(1, 1, 500));

        List<FaceKeepRules.SegmentMatch> matches = FaceKeepRules.CollectDuplicateSegmentMatches(line, [0, 1], other, [0, 1, 2]);

        Assert.Equal(new FaceKeepRules.SegmentMatch(0, 1, 0, 2), Assert.Single(matches));
    }

    [Fact]
    public void ZeroScoreLineEntersGreedyLoopEvenWhenRoundedAverageIsNegative()
    {
        DimensionRunContext context = CreateContext([]);
        // Scores: -4, -4, 0, 4 -> average = -4/4 = -1 (rounded = -1).
        // Line with score 0 > -1 still enters because score.Total <= MergeLineMinScore (0).
        DimLine lowA = Chain(context, 11, 5000, [0, 1000], ["L1", "L2"], [301, 302], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50) { CollisionCount = 5 }, // -4
        };
        DimLine lowB = Chain(context, 12, 8000, [0, 1000], ["L3", "L4"], [401, 402], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, -1, 50) { CollisionCount = 5 }, // -4
        };
        DimLine zeroLine = Chain(context, 13, 2000, [0, 1500], ["Z1", "Z2"], [101, 102], BoundaryWeight.Brickwork) with
        {
            Score = new DimLineScore(-1, 0, 500), // -1 + 0 + 1 = 0
        };
        DimLine high = Chain(context, 14, 0, [0, 1500], ["H1", "H2"], [101, 102], BoundaryWeight.Brickwork) with
        {
            CornerFaceReferences = ["H1", "H2"],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1 }, // 4
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([lowA, lowB, zeroLine, high], []), _ => false);

        Assert.DoesNotContain(result.Rooms, line => line.TraceId == zeroLine.TraceId);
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
        using var disableMerge = new PairMinScoreScope(pairMin: 100);
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        // Two comparable chains 2000 mm apart,
        // with equal FaceRank, score, and shift normal.
        DimLine first = Chain(context, 11, 0, [0, 500, 1500], ["A1", "X1", "B1"], [101, 102, 103], BoundaryWeight.Brickwork);
        DimLine second = Chain(context, 12, 2000, [0, 500, 1500], ["A2", "X2", "B2"], [101, 102, 103], BoundaryWeight.Brickwork);

        RunLines result = UnifiedDuplicateMerge.Resolve(context, new RunLines([first, second], []), _ => false);

        Assert.Equal(2, result.Rooms.Count);
        Assert.Contains(DimLineJournal.Lines, line => line.Contains("kept on #") && line.Contains("tie with #"));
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
    public void AuxiliaryOnlyLineWithUniqueMeasurementsIsDroppedWithoutRollingBack()
    {
        DimensionRunContext context = CreateContext([]);
        DimLine room = Chain(context, 11, 0, [0, 1500], ["A", "B"], [101, 102], BoundaryWeight.Brickwork);
        DimLine auxPerimeter = Chain(context, 1, 5000, [0, 3000, 6000], ["P1", "P2", "P3"], [501, 502, 503], BoundaryWeight.Auxiliary) with
        {
            Rooms = [],
            IsPerimeter = true,
        };

        RunLines result = UnifiedDuplicateMerge.Resolve(
            context,
            new RunLines([room], [auxPerimeter]),
            faces => faces.All(static f => f.Weight == BoundaryWeight.Auxiliary));

        Assert.Empty(result.Perimeter);
        Assert.Equal(room.TraceId, Assert.Single(result.Rooms).TraceId);
    }

    [Fact]
    public void MergeSkippedLogsPlainNearMissAndSummarizesFarGaps()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateContext([]);
        // Put PickedFace centers at y=0 (default MergeAxisScoreTests / Chain y=0 for faces) or use distinct along lengths
        // so faces coincide for merge attempt (PlanarMath.DistanceXy <= 50 mm), while segment lengths differ so removal does not apply.
        DimLine winner = Chain(context, 11, 0, 0, 1500, ["A1", "B1"], [101, 102], BoundaryWeight.RoomHole) with
        {
            Rooms = [new RoomRef(new ElementId(101), 100)],
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };
        DimLine near = Chain(context, 12, 2000, 0, 2000, ["A2", "B2"], [301, 302], BoundaryWeight.Brickwork) with
        {
            Rooms = [new RoomRef(new ElementId(102), 100)],
        };
        DimLine far = Chain(context, 13, 5000, 0, 2500, ["A3", "B3"], [401, 402], BoundaryWeight.Auxiliary) with
        {
            Rooms = [new RoomRef(new ElementId(103), 100)],
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 2),
        };
        // Re-register A2 and A3 at y = 0 (shared wall face plane with A1) so SharedFaceMerger considers them coinciding faces.
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(301)), [new XYZ(0, 0, 0)], 301, WitnessHost.Crossing)
        {
            StableKey = "A2",
            Weight = BoundaryWeight.Brickwork,
        });
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(401)), [new XYZ(0, 0, 0)], 401, WitnessHost.Crossing)
        {
            StableKey = "A3",
            Weight = BoundaryWeight.Auxiliary,
        });

        _ = UnifiedDuplicateMerge.Resolve(context, new RunLines([winner, near, far], []), _ => false);

        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("merge skipped: perp 2000>1500", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("merge skipped: far gap x", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("StayReason", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("perp 5000>1500", StringComparison.Ordinal));
    }

    private static ChainFact Fact(int traceId, double perpMm, double alongMinMm, double alongMaxMm, long[] hosts, long[]? roomIds = null)
        => new(traceId, false, 1, 0, perpMm,
            [
                new WitnessFact(alongMinMm, perpMm - 50, perpMm + 50, hosts[0], WitnessHost.Crossing),
                new WitnessFact(alongMaxMm, perpMm - 50, perpMm + 50, hosts[1], WitnessHost.Crossing),
            ],
            3000, traceId, new DimLineScore(0, 0, 50))
        {
            RoomIds = roomIds ?? [],
            ElementIds = [.. hosts],
        };

    internal static DimensionRunContext CreateContext(IReadOnlyList<PlanWallAxes.Axis> own)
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

    internal static DimLine Chain(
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
            context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(host)), [new XYZ(Mm(along[i]), Mm(offset), 0)], host, WitnessHost.Crossing)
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
            ReferenceFaces = [.. Enumerable.Range(0, keys.Length).Select(i => new FaceKey(hosts[i], Mm(along[i]), Mm(offset), 0))],
            Score = new DimLineScore(-1, -1, 50),
        };
    }
}
