using AutoDimensionModule.Core;
using Xunit;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public sealed class DuplicateLineFilterTests
{
    private static readonly DimLine TestLine = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);

    [Theory]
    [InlineData(2, 1, true)]
    [InlineData(1.0000000001, 1, false)]
    public void IdenticalFacesUseScoreToleranceAndKeepEqualNormals(double higher, double lower, bool removed)
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, higher, "a", "b"), Line(2, lower, "b", "a")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Null(result[0].Removal);
        Assert.Equal(removed, result[1].Removal is not null);
        if (removed)
        {
            Assert.True(result[1].Removal!.Value.SameFaces);
            Assert.Equal([0], result[1].Removal!.Value.CoveringLines);
        }
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void UnionCoverageRequiresEachSupporterToBeNearby(double gapMm, bool removed)
    {
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(gapMm);
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b"), Line(2, 1, "a", "x", "y"),
             Line(3, 1, "b", "u", "v") with { Line = TestLine with { PerpOffset = gap } }];

        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);

        Assert.Equal(removed, result[0].Removal is not null);
    }

    [Fact]
    public void WeightDoesNotChangeWinnerOfOppositeDuplicates()
    {
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(1300);
        (BoundaryWeight Up, BoundaryWeight Down)[] weights =
            [(BoundaryWeight.RoomHole, BoundaryWeight.RoomHole), (BoundaryWeight.RoomHole, BoundaryWeight.Brickwork), (BoundaryWeight.Brickwork, BoundaryWeight.RoomHole)];
        foreach ((BoundaryWeight up, BoundaryWeight down) in weights)
        {
            DimLine upper = TestLine with { Weight = up };
            DimLine lower = TestLine with { ShiftNormal = new XYZ(0, -1, 0), PerpOffset = gap, Weight = down };

            var result = DuplicateLineFilter.SelectSurvivingLines([At(1, 1, upper, "a", "b"), At(2, 2, lower, "a", "b")]);

            Assert.NotNull(result[0].Removal);
            Assert.Null(result[1].Removal);
        }
    }

    [Fact]
    public void AlongWallFaceOfSimilarLoserDoesNotCoverOtherLines()
    {
        DimLine far = TestLine with { AlongMin = -3, AlongMax = 7 };
        DimLine other = TestLine with { AlongMin = 3, AlongMax = 13 };
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 3, "a", "b", "c"), Line(2, 2, "a", "b", "u") with { AlongFaces = ["u"] }, At(3, 4, far, "a", "x", "y", "z"), At(4, 4, other, "b", "c", "v", "w")];

        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);

        // "u" never reaches the winner, so only a, b, c count: lines 3 and 4 cover them and the winner can go too.
        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(result[1].Removal).Similar);
        Assert.NotNull(result[0].Removal);
    }

    [Fact]
    public void HighestExactTiesSurviveEvenWithPartialCoverage()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 2, "a", "b"), Line(2, 2, "b", "a"), Line(3, 1, "a", "b"),
             Line(4, 0, "a"), Line(5, 0, "b")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Null(result[0].Removal);
        Assert.Null(result[1].Removal);
        Assert.NotNull(result[2].Removal);
    }

    [Fact]
    public void DuplicateAndEmptyKeysDoNotInflateDiagnostics()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 2, "a", "a", ""), Line(2, 1, "a", "")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision =>
        {
            Assert.Equal(1, decision.ReferenceFaceCount);
            Assert.Equal(1, decision.DuplicateCount);
            bool fullyDuplicated = decision.ReferenceFaceCount > 0 && decision.DuplicateCount == decision.ReferenceFaceCount;
            Assert.True(fullyDuplicated);
        });
        Assert.Equal([1], result[0].Partners);
        Assert.Equal([0], result[1].Partners);
        Assert.Null(result[0].Removal);
        Assert.NotNull(result[1].Removal);
    }

    [Fact]
    public void EmptyInputAndEmptyFaceSetsStayUnchanged()
    {
        var empty = DuplicateLineFilter.SelectSurvivingLines([]);
        Assert.Empty(empty);
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 2), Line(2, 1, "", "")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Equal(2, result.Length);
        Assert.All(result, decision =>
        {
            Assert.Equal(0, decision.ReferenceFaceCount);
            Assert.Equal(0, decision.DuplicateCount);
            Assert.Empty(decision.Partners);
            Assert.Null(decision.Removal);
            bool fullyDuplicated = decision.ReferenceFaceCount > 0 && decision.DuplicateCount == decision.ReferenceFaceCount;
            Assert.False(fullyDuplicated);
        });
    }

    [Fact]
    public void IdenticalFacesWithoutSharedIdStay()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [new([1], ["a"], 2, 1, TestLine), new([2], ["a"], 1, 2, TestLine)];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision =>
        {
            Assert.Equal(1, decision.ReferenceFaceCount);
            Assert.Equal(0, decision.DuplicateCount);
            Assert.Empty(decision.Partners);
            Assert.Null(decision.Removal);
        });
    }

    [Fact]
    public void CoverageBySmallerLinesRemovesAggregateRegardlessOfScore()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c"), At(2, 1, Shifted(-2, 8), "a", "b"), At(3, 1, Shifted(-2, 8), "b", "c")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
        Assert.Null(result[2].Removal);
    }

    [Fact]
    public void PartialUnionKeepsAggregate()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c", "d"), At(2, 1, Shifted(-2, 8), "a", "b"), At(3, 1, Shifted(-2, 8), "b", "c")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void SimilarSupersetRemovesSubset()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 1, "a"), Line(2, 2, "a", "b")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        var removal = Assert.IsType<DuplicateLineFilter.Removal>(result[0].Removal);
        Assert.True(removal.Similar);
        Assert.Equal([1], removal.CoveringLines);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarSharedRoomSupersetRemovesSubsetWithoutCommonElement()
    {
        DuplicateLineFilter.Candidate subset = new([1], ["a"], 1, 1, TestLine with { Rooms = [new RoomRef(new ElementId(10), 0, XYZ.Zero)] });
        DuplicateLineFilter.Candidate superset = new([2], ["a", "b"], 2, 2, TestLine with { EnteredRooms = [new RoomRef(new ElementId(10), 0, XYZ.Zero)] });

        var result = DuplicateLineFilter.SelectSurvivingLines([subset, superset]);

        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(result[0].Removal).Similar);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarWithUniqueFaceRemovesLowerScore()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 2, "a", "b", "c"), Line(2, 1, "a", "b", "u")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Null(result[0].Removal);
        Assert.Equal([0], Assert.IsType<DuplicateLineFilter.Removal>(result[1].Removal).CoveringLines);
    }

    [Fact]
    public void SimilarScoreTieWithUniqueFacesKeepsUpNormal()
    {
        DimLine down = TestLine with { ShiftNormal = new XYZ(0, -1, 0) };

        var result = DuplicateLineFilter.SelectSurvivingLines([At(1, 1, down, "a", "b", "d"), At(2, 1, TestLine, "a", "b", "u")]);

        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(result[0].Removal).Similar);
        Assert.Null(result[1].Removal);
    }

    [Fact]
    public void SimilarScoreTieWithEqualNormalKeepsBoth()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 1, "a", "b", "d"), Line(2, 1, "a", "b", "u")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void WinnerWithTakenFaceIsNotCoveredWithoutThatFace()
    {
        DimLine far = TestLine with { AlongMin = -3, AlongMax = 7 };
        DimLine other = TestLine with { AlongMin = 3, AlongMax = 13 };
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 3, "a", "b", "c"), Line(2, 2, "a", "b", "u"), At(3, 4, far, "a", "x", "y", "z"), At(4, 4, other, "b", "c", "v", "w")];

        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);

        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(result[1].Removal).Similar);
        Assert.Null(result[0].Removal);
    }

    [Fact]
    public void CrossingMetadataDoesNotProtectSimilarSubsetFromWholeLineRemoval()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 2, "a", "b", "c"), Line(2, 1, "a", "b") with { CrossingFaces = ["a"] }];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Null(result[0].Removal);
        Assert.NotNull(result[1].Removal);
        Assert.Equal(["a"], candidates[1].CrossingFaces);
    }

    [Fact]
    public void SimilarSupersetWithDifferentGeometryKeepsBoth()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 1, "a"), At(2, 2, Shifted(-2, 8), "a", "b")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void TextMarginDoesNotBreakScoreAndNormalTie()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 1, "a", "b") with { Line = Margin(0) }, Line(2, 1, "a", "b", "c") with { Line = Margin(1) }];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void HigherScoreSubsetRemovesLowerScoreSuperset()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 3, "a", "b"), Line(2, 2, "a", "b", "c")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Null(result[0].Removal);
        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(result[1].Removal).Similar);
    }

    [Fact]
    public void SmallerTextMarginSupersetDoesNotRemoveHigherMarginSubset()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 1, "a", "b") with { Line = Margin(1) }, Line(2, 1, "a", "b", "c") with { Line = Margin(0) }];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void SimilarRemovalIsPermutationStable()
    {
        DuplicateLineFilter.Candidate[] original = [Line(1, 2, "a", "b", "c"), Line(2, 1, "a", "b")];
        for (int i = 0; i < original.Length; i++)
        {
            DuplicateLineFilter.Candidate[] candidates = [.. original.Skip(i), .. original.Take(i)];
            var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
            for (int k = 0; k < candidates.Length; k++)
            {
                Assert.Equal(candidates[k].TraceId == 2, result[k].Removal is not null);
            }
        }
    }

    [Fact]
    public void CoverageByEqualSizeLinesKeepsAllLines()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 1, "a", "b"), Line(2, 1, "b", "c"), Line(3, 1, "a", "c")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
        var keptFaces = new HashSet<string>();
        for (int i = 0; i < candidates.Length; i++)
        {
            if (result[i].Removal is null)
            {
                keptFaces.UnionWith(candidates[i].Faces);
            }
        }
        string[] union = [.. keptFaces.OrderBy(face => face)];
        Assert.Equal(["a", "b", "c"], union);
    }

    [Fact]
    public void PermutationsPreserveDecisionsByTraceId()
    {
        DuplicateLineFilter.Candidate[] original =
            [Line(3, 1, "b", "z", "t"), Line(1, 100, "a", "b"), Line(2, 1, "a", "x", "y")];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] permutation in permutations)
        {
            DuplicateLineFilter.Candidate[] candidates = [.. permutation.Select(i => original[i])];
            var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
            for (int i = 0; i < candidates.Length; i++)
            {
                bool shouldRemove = candidates[i].TraceId == 1;
                bool removed = result[i].Removal is not null;
                Assert.Equal(shouldRemove, removed);
                if (result[i].Removal is { } removal)
                {
                    int[] witnesses = [.. removal.CoveringLines.Select(partner => candidates[partner].TraceId)];
                    Assert.Equal([2, 3], witnesses);
                }
            }
        }
    }

    [Fact]
    public void PartialSharedFacesStayForBothLinesAtStage12()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "d"), Line(2, 1, "a", "c", "e") with { CrossingFaces = ["a"] }];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
        Assert.Equal(["a", "b", "d"], candidates[0].Faces);
        Assert.Equal(["a", "c", "e"], candidates[1].Faces);
        Assert.Equal(3, result[0].ReferenceFaceCount);
        Assert.Equal(1, result[0].DuplicateCount);
    }

    [Fact]
    public void CrossingMetadataDoesNotProtectWholeLineDuplicates()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b") with { CrossingFaces = ["a", "b"] },
             Line(2, 1, "a", "b") with { CrossingFaces = ["a", "b"] },
             Line(3, 1, "a") with { CrossingFaces = ["a"] },
             Line(4, 1, "b") with { CrossingFaces = ["b"] },
             Line(5, 200, "a", "b")];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result.Take(4), decision => Assert.NotNull(decision.Removal));
        Assert.Null(result[4].Removal);
        Assert.Equal(["a", "b"], candidates[0].CrossingFaces);
    }

    [Fact]
    public void CrossingUnrelatedFaceDoesNotSuppressUniqueWholeLines()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [At(1, 1, Shifted(2, 12), "a", "unique") with { CrossingFaces = ["unique"] },
             Line(2, 2, "a", "b") with { CrossingFaces = ["b"] },
             new DuplicateLineFilter.Candidate([2], ["unique"], 3, 3, TestLine) { CrossingFaces = ["unique"] }];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
        Assert.Equal(["a", "unique"], candidates[0].Faces);
    }

    [Fact]
    public void HigherScoreSupersetRemovesWholeCrossingLine()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c"), Line(2, 1, "a", "b") with { CrossingFaces = ["a"] }];
        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.Null(result[0].Removal);
        Assert.NotNull(result[1].Removal);
        Assert.Equal(["a"], candidates[1].CrossingFaces);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CoverageUsesOtherRemainingSupportersRegardlessOfFaceCount(bool smaller)
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b"), Line(2, 1, "a", "x", "y"),
             smaller ? Line(3, 1, "b") : At(3, 1, Shifted(2, 12), "b", "z")];

        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);

        Assert.Equal(!smaller, result[0].Removal is not null);
        // Одногранная линия сначала уступает похожей: удалённая грань больше не покрывает агрегат.
        Assert.Equal(smaller, result[2].Removal is not null);
    }

    [Fact]
    public void PartialCoverageByLargerLinesKeepsUniqueFace()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "unique"), Line(2, 1, "a", "x", "y", "z"),
             Line(3, 1, "b", "u", "v", "w")];

        var result = DuplicateLineFilter.SelectSurvivingLines(candidates);

        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Theory]
    [InlineData(499, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void SimilarLengthBoundary(double differenceMm, bool expected)
    {
        double difference = RevitUtils.Helpers.UnitManager.MmToFoot(differenceMm);
        DuplicateLineFilter.Candidate second = At(2, 1, Shifted(-difference / 2, TestLine.AlongMax + difference / 2), "a", "b");
        Assert.Equal(expected, DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), second));
    }

    [Theory]
    [InlineData(500, 0, true)]
    [InlineData(0, 500, true)]
    [InlineData(501, 1, false)]
    [InlineData(1, 501, false)]
    public void SimilarEndsBoundary(double startMm, double endMm, bool expected)
    {
        double start = RevitUtils.Helpers.UnitManager.MmToFoot(startMm);
        double end = RevitUtils.Helpers.UnitManager.MmToFoot(endMm);
        DuplicateLineFilter.Candidate second = At(2, 1, Shifted(start, TestLine.AlongMax + end), "a", "b");
        Assert.Equal(expected, DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), second));
    }

    [Theory]
    [InlineData(2999, true)]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void SimilarPerpBoundary(double gapMm, bool expected)
    {
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(gapMm);
        DuplicateLineFilter.Candidate second = At(2, 1, TestLine with { PerpOffset = gap }, "a", "b");
        Assert.Equal(expected, DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), second));
    }

    [Theory]
    [InlineData(100, 98, 49, false)]
    [InlineData(100, 98, 50, true)]
    [InlineData(100, 98, 51, true)]
    [InlineData(98, 100, 49, false)]
    [InlineData(98, 100, 50, true)]
    public void SimilarSharedFaceShareBoundary(int firstCount, int secondCount, int shared, bool expected)
    {
        DuplicateLineFilter.Candidate first = new([1], Generated("a", firstCount, shared), 1, 1, TestLine);
        DuplicateLineFilter.Candidate second = new([1], Generated("b", secondCount, shared), 1, 2, TestLine);
        Assert.Equal(expected, DuplicateLineFilter.AreSimilarCandidates(first, second));
    }

    [Fact]
    public void SimilarShareBoundaryHoldsForNonHalfShare()
    {
        double saved = DimensionThresholds.SimilarLineSharedShare;
        try
        {
            DimensionThresholds.SimilarLineSharedShare = 0.28;
            DuplicateLineFilter.Candidate first = new([1], Generated("a", 25, 7), 1, 1, TestLine);
            DuplicateLineFilter.Candidate second = new([1], Generated("b", 25, 7), 1, 2, TestLine);
            Assert.True(DuplicateLineFilter.AreSimilarCandidates(first, second));
        }
        finally
        {
            DimensionThresholds.SimilarLineSharedShare = saved;
        }
    }

    [Fact]
    public void SimilarAcceptsOppositeDirectionsAndNormals()
    {
        DuplicateLineFilter.Candidate second = At(2, 1, TestLine with
        {
            Direction = XYZ.BasisX.Negate(),
            ShiftNormal = XYZ.BasisY.Negate(),
            AlongMin = -10,
            AlongMax = 0,
        }, "a", "b");

        Assert.True(DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), second));
    }

    [Fact]
    public void SimilarRejectsAlmostParallelPair()
    {
        double angle = 0.01 * Math.PI / 180;
        var direction = new XYZ(Math.Cos(angle), Math.Sin(angle), 0);
        var normal = new XYZ(-Math.Sin(angle), Math.Cos(angle), 0);
        DuplicateLineFilter.Candidate second = At(2, 1, TestLine with { Direction = direction, ShiftNormal = normal }, "a", "b");

        Assert.False(DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), second));
    }

    [Fact]
    public void SimilarRequiresCommonIdOrRoom()
    {
        DuplicateLineFilter.Candidate first = new([1], ["a", "b"], 1, 1, TestLine);
        DuplicateLineFilter.Candidate second = new([2], ["a", "b"], 1, 2, TestLine);

        Assert.False(DuplicateLineFilter.AreSimilarCandidates(first, second));
    }

    [Fact]
    public void SimilarAcceptsSharedEnteredRoomWithoutCommonId()
    {
        DuplicateLineFilter.Candidate first = new([1], ["a", "b"], 1, 1, TestLine with { Rooms = [new RoomRef(new ElementId(10), 0, XYZ.Zero)] });
        DuplicateLineFilter.Candidate second = new([2], ["a", "b"], 1, 2, TestLine with { EnteredRooms = [new RoomRef(new ElementId(10), 0, XYZ.Zero)] });

        Assert.True(DuplicateLineFilter.AreSimilarCandidates(first, second));
    }

    [Fact]
    public void SimilarRejectsEmptyFaceSets()
    {
        Assert.False(DuplicateLineFilter.AreSimilarCandidates(Line(1, 1), Line(2, 1, "a", "b")));
        Assert.False(DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "", ""), Line(2, 1, "a", "b")));
        Assert.False(DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), Line(2, 1)));
    }

    [Fact]
    public void SimilarRejectsDisjointFaceSets()
    {
        Assert.False(DuplicateLineFilter.AreSimilarCandidates(Line(1, 1, "a", "b"), Line(2, 1, "c", "d")));
    }

    [Fact]
    public void SameHostDoesNotOverrideGeometry()
    {
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(3001);
        DuplicateLineFilter.Candidate first = Line(1, 1, "a", "b") with { Line = TestLine with { HostId = 7 } };
        DuplicateLineFilter.Candidate second = At(2, 1, TestLine with { HostId = 7, PerpOffset = gap }, "a", "b");

        Assert.False(DuplicateLineFilter.AreSimilarCandidates(first, second));
    }

    [Fact]
    public void IdenticalFaceTiesUseNormalAndAnchorAtBestScoreInEveryPermutation()
    {
        DuplicateLineFilter.Candidate[] original =
        [
            At(1, 5.00, TestLine with { ShiftNormal = XYZ.BasisY }, "a", "b"),
            At(2, 5.04, TestLine with { ShiftNormal = XYZ.BasisY.Negate() }, "a", "b"),
            At(3, 5.08, TestLine with { ShiftNormal = XYZ.BasisY.Negate() }, "a", "b"),
        ];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] permutation in permutations)
        {
            DuplicateLineFilter.Candidate[] candidates = [.. permutation.Select(i => original[i])];
            var decisions = DuplicateLineFilter.SelectSurvivingLines(candidates);
            Assert.Equal([2, 3], candidates.Where((_, i) => decisions[i].Removal is null)
                .Select(candidate => candidate.TraceId).OrderBy(id => id));
        }
    }

    [Fact]
    public void CyclicCoverageRemovesWorstThenRechecksLiveSupportersInEveryPermutation()
    {
        DuplicateLineFilter.Candidate[] original =
            [Line(1, 1, "a", "b"), At(2, 2, Shifted(2, 12), "b", "c"), At(3, 3, Shifted(4, 14), "a", "c")];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] permutation in permutations)
        {
            DuplicateLineFilter.Candidate[] candidates = [.. permutation.Select(i => original[i])];
            var decisions = DuplicateLineFilter.SelectSurvivingLines(candidates);
            Assert.Equal([2, 3], candidates.Where((_, i) => decisions[i].Removal is null)
                .Select(candidate => candidate.TraceId).OrderBy(id => id));
            int removed = Array.FindIndex(decisions, decision => decision.Removal is not null);
            Assert.All(decisions[removed].Removal!.Value.CoveringLines, i => Assert.Null(decisions[i].Removal));
        }
    }

    [Fact]
    public void CoverageUsesSmallerLinesWithoutRequiringAnIndividualSegment()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c"), At(2, 1, Shifted(-2, 8), "a"), At(3, 2, Shifted(-2, 8), "b", "c")];
        var decisions = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.NotNull(decisions[0].Removal);
        Assert.Null(decisions[1].Removal);
        Assert.Null(decisions[2].Removal);
    }

    [Fact]
    public void IndependentCoverageTiesCanBothBeRemovedWithoutChoosingBetweenThem()
    {
        DuplicateLineFilter.Candidate[] candidates =
        [
            Line(1, 100, "a", "b"),
            Line(2, 1, "a", "x", "y"),
            Line(3, 1, "b", "u", "v"),
            new([2], ["c", "d"], 100, 4, TestLine),
            new([2], ["c", "p", "q"], 1, 5, TestLine),
            new([2], ["d", "r", "s"], 1, 6, TestLine),
        ];
        var decisions = DuplicateLineFilter.SelectSurvivingLines(candidates);
        Assert.NotNull(decisions[0].Removal);
        Assert.NotNull(decisions[3].Removal);
        Assert.All(new[] { 1, 2, 4, 5 }, i => Assert.Null(decisions[i].Removal));
    }

    [Fact]
    public void PartialFaceNeighborDoesNotChangeMutualDuplicateTieAnchor()
    {
        DuplicateLineFilter.Candidate[] original =
        [
            At(1, 5.00, TestLine with { ShiftNormal = XYZ.BasisY }, "a", "b"),
            At(2, 5.04, TestLine with { ShiftNormal = XYZ.BasisY.Negate() }, "a", "b"),
            At(3, 5.08, Shifted(2, 12), "a", "c"),
        ];
        int[][] permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        foreach (int[] permutation in permutations)
        {
            DuplicateLineFilter.Candidate[] candidates = [.. permutation.Select(i => original[i])];
            var decisions = DuplicateLineFilter.SelectSurvivingLines(candidates);
            Assert.Equal([1, 3], candidates.Where((_, i) => decisions[i].Removal is null)
                .Select(candidate => candidate.TraceId).OrderBy(id => id));
        }
    }

    private static DuplicateLineFilter.Candidate Line(int traceId, double score, params string[] faces)
    {
        return new DuplicateLineFilter.Candidate([1], faces, score, traceId, TestLine);
    }

    private static DuplicateLineFilter.Candidate At(int traceId, double score, DimLine line, params string[] faces)
    {
        return new DuplicateLineFilter.Candidate([1], faces, score, traceId, line);
    }

    private static DimLine Shifted(double alongMin, double alongMax) => TestLine with { AlongMin = alongMin, AlongMax = alongMax };

    private static DimLine Margin(double textMargin)
        => TestLine with { Score = new DimLineScore(0, 0, 0) { TextMargin = textMargin } };

    private static string[] Generated(string prefix, int count, int shared)
    {
        return
        [
            .. Enumerable.Range(0, shared).Select(static index => "s" + index),
            .. Enumerable.Range(0, count - shared).Select(index => prefix + index),
        ];
    }
}
