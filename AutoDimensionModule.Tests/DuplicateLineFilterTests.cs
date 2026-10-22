using AutoDimensionModule.Core;
using Xunit;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public sealed class DuplicateLineFilterTests
{
    private static readonly DimLine TestLine = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1.0000000001, 1)]
    public void IdenticalFacesRemoveExactlyLowerScore(double higher, double lower)
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, higher, "a", "b"), Line(2, lower, "b", "a")];
        var result = DuplicateLineFilter.Apply(candidates);
        Assert.Null(result[0].Removal);
        var removal = Assert.IsType<DuplicateLineFilter.Removal>(result[1].Removal);
        Assert.True(removal.SameFaces);
        Assert.Equal([0], removal.CoveringLines);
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

        var result = DuplicateLineFilter.Apply(candidates);

        Assert.Equal(removed, result[0].Removal is not null);
    }

    [Fact]
    public void HighestExactTiesSurviveEvenWithPartialCoverage()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 2, "a", "b"), Line(2, 2, "b", "a"), Line(3, 1, "a", "b"),
             Line(4, 0, "a"), Line(5, 0, "b")];
        var result = DuplicateLineFilter.Apply(candidates);
        Assert.Null(result[0].Removal);
        Assert.Null(result[1].Removal);
        Assert.NotNull(result[2].Removal);
    }

    [Fact]
    public void DuplicateAndEmptyKeysDoNotInflateDiagnostics()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 2, "a", "a", ""), Line(2, 1, "a", "")];
        var result = DuplicateLineFilter.Apply(candidates);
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
        var empty = DuplicateLineFilter.Apply([]);
        Assert.Empty(empty);
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 2), Line(2, 1, "", "")];
        var result = DuplicateLineFilter.Apply(candidates);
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
        var result = DuplicateLineFilter.Apply(candidates);
        Assert.All(result, decision =>
        {
            Assert.Equal(1, decision.ReferenceFaceCount);
            Assert.Equal(0, decision.DuplicateCount);
            Assert.Empty(decision.Partners);
            Assert.Null(decision.Removal);
        });
    }

    [Fact]
    public void CoverageBySmallerLinesKeepsAggregateRegardlessOfScore()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c"), Line(2, 1, "a", "b"), Line(3, 1, "b", "c")];
        var result = DuplicateLineFilter.Apply(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void PartialUnionKeepsAggregate()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c", "d"), Line(2, 1, "a", "b"), Line(3, 1, "b", "c")];
        var result = DuplicateLineFilter.Apply(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void SingleStrictSupersetDoesNotRemoveSubset()
    {
        DuplicateLineFilter.Candidate[] candidates = [Line(1, 1, "a"), Line(2, 2, "a", "b")];
        var result = DuplicateLineFilter.Apply(candidates);
        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    [Fact]
    public void CoverageByEqualSizeLinesKeepsAllLines()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 1, "a", "b"), Line(2, 1, "b", "c"), Line(3, 1, "a", "c")];
        var result = DuplicateLineFilter.Apply(candidates);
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
            var result = DuplicateLineFilter.Apply(candidates);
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
    public void SharedFaceStaysOnlyWithCrossingLineRegardlessOfScore()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b"), Line(2, 1, "a", "c") with { CrossingFaces = ["a"] }];

        var result = DuplicateLineFilter.Apply(candidates);

        string[][] owners = [.. candidates.Select(static candidate => candidate.CrossingFaces)];
        string[][] excluded = DuplicateLineFilter.CrossingExclusions(candidates, owners);
        Assert.Equal(["a"], excluded[0]);
        Assert.Empty(excluded[1]);
        Assert.All(result, decision => Assert.Null(decision.Removal));
        Assert.Equal(2, result[0].ReferenceFaceCount);
        Assert.Equal(1, result[0].DuplicateCount);
    }

    [Fact]
    public void AllCrossingLinesKeepSharedFacesDespiteDifferentScoresAndUnionCoverage()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b") with { CrossingFaces = ["a", "b"] },
             Line(2, 1, "a", "b") with { CrossingFaces = ["a", "b"] },
             Line(3, 1, "a") with { CrossingFaces = ["a"] },
             Line(4, 1, "b") with { CrossingFaces = ["b"] },
             Line(5, 200, "a", "b")];

        var result = DuplicateLineFilter.Apply(candidates);

        Assert.All(result.Take(4), decision => Assert.Null(decision.Removal));
        string[][] owners = [.. candidates.Select(static candidate => candidate.CrossingFaces)];
        string[][] excluded = DuplicateLineFilter.CrossingExclusions(candidates, owners);
        Assert.All(excluded.Take(4), faces => Assert.Empty(faces));
        Assert.Equal(["a", "b"], excluded[4].OrderBy(face => face));
    }

    [Fact]
    public void CrossingUnrelatedFaceDoesNotSuppressSharedFaceOrUniqueReferences()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 1, "a", "unique") with { CrossingFaces = ["unique"] },
             Line(2, 2, "a", "b") with { CrossingFaces = ["b"] },
             new DuplicateLineFilter.Candidate([2], ["unique"], 3, 3, TestLine) { CrossingFaces = ["unique"] }];

        string[][] owners = [.. candidates.Select(static candidate => candidate.CrossingFaces)];
        string[][] excluded = DuplicateLineFilter.CrossingExclusions(candidates, owners);

        Assert.All(excluded, faces => Assert.Empty(faces));
    }

    [Fact]
    public void NonCrossingHigherScoreCannotDeleteCrossingOwnerAfterFiltering()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "c"), Line(2, 1, "a", "b") with { CrossingFaces = ["a"] }];

        var result = DuplicateLineFilter.Apply(candidates);

        string[][] owners = [.. candidates.Select(static candidate => candidate.CrossingFaces)];
        string[][] excluded = DuplicateLineFilter.CrossingExclusions(candidates, owners);
        Assert.Equal(["a"], excluded[0]);
        Assert.Null(result[1].Removal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CoverageRequiresEverySupporterToHaveStrictlyMoreFaces(bool smaller)
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b"), Line(2, 1, "a", "x", "y"),
             smaller ? Line(3, 1, "b") : Line(3, 1, "b", "z")];

        var result = DuplicateLineFilter.Apply(candidates);

        Assert.Null(result[0].Removal);
    }

    [Fact]
    public void PartialCoverageByLargerLinesKeepsUniqueFace()
    {
        DuplicateLineFilter.Candidate[] candidates =
            [Line(1, 100, "a", "b", "unique"), Line(2, 1, "a", "x", "y", "z"),
             Line(3, 1, "b", "u", "v", "w")];

        var result = DuplicateLineFilter.Apply(candidates);

        Assert.All(result, decision => Assert.Null(decision.Removal));
    }

    private static DuplicateLineFilter.Candidate Line(int traceId, double score, params string[] faces)
    {
        return new DuplicateLineFilter.Candidate([1], faces, score, traceId, TestLine);
    }
}
