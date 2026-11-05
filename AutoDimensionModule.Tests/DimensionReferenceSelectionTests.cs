using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionReferenceSelectionTests
{
    [Theory]
    [InlineData(3000, 0, true)]
    [InlineData(-3000, 0, true)]
    [InlineData(3001, 0, false)]
    [InlineData(-3001, 0, false)]
    [InlineData(0, 3969, true)]
    [InlineData(0, 3996, false)]
    [InlineData(0, 3997, false)]
    [InlineData(0, 4000, false)]
    [InlineData(0, 5000, false)]
    public void DuplicateRemovalAndDiagnosticsRequireNearbyOverlappingLines(double gapMm, double startMm, bool neighbours)
    {
        double end = RevitUtils.Helpers.UnitManager.MmToFoot(4000);
        double start = RevitUtils.Helpers.UnitManager.MmToFoot(startMm);
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(gapMm);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, end, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(line with { AlongMin = start, AlongMax = start + end, PerpOffset = gap, TraceId = 2,
                Score = new DimLineScore(1, 0, 0, 1000) },
                [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Equal(neighbours, decisions[0].Removal is not null);
        Assert.All(decisions, decision => Assert.Equal(neighbours ? 2 : 0, decision.Line.DuplicateFaces));
        Assert.Equal(neighbours ? [2] : Array.Empty<int>(), decisions[0].Line.DuplicateWith);
    }

    [Theory]
    [InlineData(3000, true)]
    [InlineData(3001, false)]
    public void CrossingMetadataNeverStripsAnotherLinesFaces(double gapMm, bool excluded)
    {
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(gapMm);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("shared", 1, 0), Candidate("own", 2, 1000)]),
            new(line with { PerpOffset = gap }, [1, 3],
                [Candidate("shared", 1, 0, true), Candidate("cross", 3, 2000)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Empty(decisions[0].References.ExcludedFaces);
        Assert.Equal(2, decisions[0].References.Selected.Faces.Count);
        Assert.Equal(excluded ? 1 : 0, decisions[0].Line.DuplicateFaces);
    }

    [Fact]
    public void DensityUsesFaceCentersInsteadOfClippedSelectionPositions()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0.4, 0.5, 0.6, 1000, CollisionCount: 4) { OwnWall = -0.2 },
        };
        DimensionReferenceSelection.Input input = new(line, [1, 2],
            [Candidate("a", 1, 0) with { AlongMm = 100.25 }, Candidate("b", 2, 1000) with { AlongMm = 130.25 }]);

        var result = Assert.Single(DimensionReferenceSelection.EvaluateLineCandidates([input]));
        DimLineScore score = result.Line.Score!.Value;

        Assert.Equal(30, score.DensityStepMm);
        Assert.Equal(1, score.CrowdedCount);
        Assert.Equal(line.Score!.Value with { DensityStepMm = 30, CrowdedCount = 1 }, score);
        Assert.Equal(1000, input.Line.Score!.Value.DensityStepMm);
    }

    [Fact]
    public void SelectedFacesRefreshDensityBeforeComparingIdenticalFaceSets()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 0, 10, CrowdedCount: 1, CollisionCount: 4),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(line with { TraceId = 2, Score = line.Score!.Value with { CrowdedCount = 0, CollisionCount = 5 } },
                [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Null(decisions[0].Removal);
        Assert.Equal([0], decisions[1].Removal!.Value.CoveringLines);
        Assert.All(decisions, decision => Assert.Equal(1000, decision.Line.Score!.Value.DensityStepMm));
        Assert.All(decisions, decision => Assert.Equal(0, decision.Line.Score!.Value.CrowdedCount));
        Assert.Equal(4, decisions[0].Line.Score!.Value.CollisionCount);
        Assert.Equal(5, decisions[1].Line.Score!.Value.CollisionCount);
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(true, 1, true)]
    [InlineData(true, 2, false)]
    [InlineData(false, 0, false)]
    [InlineData(false, 1, false)]
    public void FallbackRequiresPerpendicularOnlyAndFewerThanTwoFaces(bool perpendicularOnly, int primaryCount, bool expectedFallback)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = perpendicularOnly,
            StrippedIds = [2, 3],
        };
        var calls = new List<long[]>();
        List<string> Collect(IReadOnlyList<long> ids)
        {
            calls.Add([.. ids]);
            List<string> faces = ids.Contains(3) ? ["a", "b"] : [.. Enumerable.Repeat("a", primaryCount)];
            return faces;
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1, 2], Collect);
        int expectedCalls = expectedFallback ? 2 : 1;
        long[] expectedIds = expectedFallback ? [1, 2, 3] : [1, 2];
        int expectedFaces = expectedFallback ? 2 : primaryCount;

        Assert.Equal(expectedFallback, selected.UsesParallelFallback);
        Assert.Equal(expectedCalls, calls.Count);
        Assert.Equal(expectedIds, selected.Ids);
        Assert.Equal(expectedFaces, selected.Faces.Count);
    }

    [Fact]
    public void NoStrippedIdsKeepsPrimaryFaces()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []) { PerpendicularOnly = true };
        int calls = 0;
        List<string> Collect(IReadOnlyList<long> ids)
        {
            Assert.Equal([1], ids);
            calls++;
            return ["a"];
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect);

        Assert.False(selected.UsesParallelFallback);
        Assert.Equal(1, calls);
        Assert.Equal(["a"], selected.Faces);
    }

    [Fact]
    public void UniqueFallbackFacePreventsFalseFullDuplicate()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        List<string> Collect(IReadOnlyList<long> ids)
        {
            List<string> faces = ids.Contains(2) ? ["a", "unique"] : ["a"];
            return faces;
        }
        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect);
        long[][] ids = [[.. selected.Ids], [1]];
        string[][] faces = [[.. selected.Faces], ["a"]];
        var (counts, _) = ReferenceLedger.CountSharedDuplicates(ids, faces, [line, line]);
        DimLine marked = line with { DuplicateFaces = counts[0], ReferenceFaceCount = selected.Faces.Count };

        Assert.True(selected.UsesParallelFallback);
        Assert.False(marked.AllFacesDuplicated);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void FallbackIdsAndFacesAllowFullDuplicate(int primaryCount)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        List<string> Collect(IReadOnlyList<long> ids)
        {
            List<string> faces = ids.Contains(2) ? ["a", "b"] : [.. Enumerable.Repeat("a", primaryCount)];
            return faces;
        }
        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect);
        long[][] ids = [[.. selected.Ids], [2]];
        string[][] faces = [[.. selected.Faces], ["a", "b"]];
        var (counts, _) = ReferenceLedger.CountSharedDuplicates(ids, faces, [line, line]);
        DimLine marked = line with { DuplicateFaces = counts[0], ReferenceFaceCount = selected.Faces.Count };

        Assert.True(selected.UsesParallelFallback);
        Assert.True(marked.AllFacesDuplicated);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void SuppliedPrimaryFacesAreNotCollectedAgain(int primaryCount, int expectedCalls)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        List<string> primaryFaces = [.. Enumerable.Repeat("a", primaryCount)];
        int calls = 0;
        List<string> Collect(IReadOnlyList<long> ids)
        {
            Assert.Equal([1, 2], ids);
            calls++;
            return ["a", "b"];
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect, primaryFaces);

        Assert.Equal(expectedCalls, calls);
        bool expectedFallback = primaryCount < 2;
        Assert.Equal(expectedFallback, selected.UsesParallelFallback);
        if (!expectedFallback)
        {
            Assert.Same(primaryFaces, selected.Faces);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcludedDuplicateFacesCannotReturnThroughPrimaryOrFallbackCollection(bool fallback)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = fallback,
            StrippedIds = [2],
        };
        Face[] faces = [new("shared", 1, 0), new("unique", 1, 1000)];
        int calls = 0;
        List<string> Collect(IReadOnlyList<long> ids)
        {
            calls++;
            return Select(faces, ids, ["shared"]);
        }

        var selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect);

        Assert.Equal(["unique"], selected.Faces);
        Assert.Equal(fallback, selected.UsesParallelFallback);
        Assert.Equal(fallback ? 2 : 1, calls);
    }

    [Fact]
    public void ExcludingSharedPrimaryFaceAllowsFallbackToRecoverSecondUniqueReference()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        Face[] faces = [new("shared", 1, 0), new("unique", 1, 1000), new("fallback-unique", 2, 2000)];
        List<string> Collect(IReadOnlyList<long> ids)
            => Select(faces, ids, ["shared"]);

        var selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect);

        Assert.True(selected.UsesParallelFallback);
        Assert.Equal(["unique", "fallback-unique"], selected.Faces);
        Assert.Equal([1, 2], selected.Ids);
    }

    [Fact]
    public void FallbackUsesOnlyItsOwnLineSelection()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [3, 4],
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1], [Candidate("x", 1, 0), Candidate("u", 3, 1000), Candidate("z", 4, 3000, true)]),
            new(line with { StrippedIds = [] }, [1, 5], [Candidate("x", 1, 0, true), Candidate("b", 5, 4000)]),
        ];
        var decisions = DimensionReferenceSelection.PrepareReferenceDecisions(inputs);
        Assert.True(decisions[0].Selected.UsesParallelFallback);
        Assert.Equal([0, 1, 2], decisions[0].Selected.Faces);
        Assert.Equal(["z"], decisions[0].CrossingFaces);
        Assert.All(decisions, decision => Assert.Empty(decision.ExcludedFaces));
    }

    [Fact]
    public void EvaluationRemovesWeakerFallbackDuplicateAndKeepsOriginalDiagnostics()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            PerpendicularOnly = true,
            StrippedIds = [2],
            Score = new DimLineScore(0, 0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(line with { TraceId = 10, StrippedIds = [], Score = new DimLineScore(1, 0, 0, 1000) },
                [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.True(decisions[0].References.Selected.UsesParallelFallback);
        Assert.Equal([0, 1], decisions[0].References.Selected.Faces);
        var removal = Assert.IsType<DuplicateLineFilter.Removal>(decisions[0].Removal);
        Assert.Equal([1], removal.CoveringLines);
        Assert.Null(decisions[1].Removal);
        Assert.All(decisions, decision => Assert.Equal(2, decision.Line.ReferenceFaceCount));
        Assert.All(decisions, decision => Assert.Equal(2, decision.Line.DuplicateFaces));
        Assert.Equal([10], decisions[0].Line.DuplicateWith);
        Assert.Equal([20], decisions[1].Line.DuplicateWith);
    }

    [Fact]
    public void EvaluationKeepsOriginalFacesAndSharedDiagnostics()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("shared", 1, 0), Candidate("own", 2, 1000)]),
            new(line with { TraceId = 2 }, [1, 3], [Candidate("shared", 1, 0, true), Candidate("cross", 3, 2000)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Equal([0, 1], decisions[0].References.Selected.Faces);
        Assert.Empty(decisions[0].References.ExcludedFaces);
        Assert.Equal(1000, decisions[0].Line.Score!.Value.DensityStepMm);
        Assert.Equal(["shared"], decisions[1].References.CrossingFaces);
        Assert.All(decisions, decision => Assert.Null(decision.Removal));
        Assert.All(decisions, decision => Assert.Equal(2, decision.Line.ReferenceFaceCount));
        Assert.All(decisions, decision => Assert.Equal(1, decision.Line.DuplicateFaces));
        Assert.Equal([2], decisions[0].Line.DuplicateWith);
    }

    private readonly record struct Face(string Key, long Id, double Along);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnselectedCrossingFaceCannotTakeReferenceFromOtherLine(bool suppressedByNearFace)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = suppressedByNearFace ? [] : [1],
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line with { StrippedIds = [] }, [1, 2], [Candidate("f", 1, 0), Candidate("u", 2, 1000)]),
            suppressedByNearFace
                ? new(line, [1, 3, 4], [Candidate("f", 1, 0, true), Candidate("p", 3, 10, thickness: 50), Candidate("q", 4, 1000)])
                : new(line, [3, 4], [Candidate("f", 1, 0, true), Candidate("p", 3, 1000), Candidate("q", 4, 2000)]),
        ];

        DimensionReferenceSelection.Decision[] decisions = DimensionReferenceSelection.PrepareReferenceDecisions(inputs);

        Assert.Equal(2, decisions.Length);
        Assert.Equal(["f", "u"], decisions[0].Selected.Faces.Select(index => inputs[0].Faces[index].Key));
        Assert.Empty(decisions[0].ExcludedFaces);
        Assert.Empty(decisions[1].CrossingFaces);
        Assert.False(decisions[1].Selected.UsesParallelFallback);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherLinesCrossingFaceCannotTriggerFallbackOrStripFaces(bool otherCrosses)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            PerpendicularOnly = true,
            StrippedIds = [3, 4],
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("x", 1, 0), Candidate("u", 2, 1000), Candidate("y", 3, 2000), Candidate("z", 4, 3000, true)]),
            new(line with { StrippedIds = [] }, [1, 5], [Candidate("x", 1, 0, true), Candidate("b", 5, 4000)]),
            new(line with { StrippedIds = [] }, [3, 6], [Candidate("y", 3, 2000, true), Candidate("c", 6, 5000)]),
            new(line with { StrippedIds = [] }, [4, 7], [Candidate("z", 4, 3000, otherCrosses), Candidate("d", 7, 6000)]),
        ];

        DimensionReferenceSelection.Decision[] decisions = DimensionReferenceSelection.PrepareReferenceDecisions(inputs);

        Assert.Equal(4, decisions.Length);
        Assert.Equal(["x", "u"], decisions[0].Selected.Faces.Select(index => inputs[0].Faces[index].Key));
        Assert.False(decisions[0].Selected.UsesParallelFallback);
        Assert.Empty(decisions[0].CrossingFaces);
        string[] expectedExcluded = [];
        string[] expectedFaces = ["z", "d"];
        Assert.Equal(expectedExcluded, decisions[3].ExcludedFaces);
        Assert.Equal(expectedFaces, decisions[3].Selected.Faces.Select(index => inputs[3].Faces[index].Key));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GridDoesNotAffectIdenticalFaceWinnerOrDiagnostics(bool sameGrid)
    {
        var score = new DimLineScore(0, 0, 0, 0, 0, 0);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Score = score, TraceId = 1 };
        var firstGrid = Candidate("grid", 3, 2000) with { Pick = new DimensionFacePick(0, 1000, 2000, 3, IsGrid: true) };
        var secondGrid = Candidate(sameGrid ? "grid" : "other-grid", 4, 3000) with { Pick = new DimensionFacePick(0, 1000, 3000, 4, IsGrid: true) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), firstGrid]),
            new(line with { TraceId = 2, Score = score with { Gap = 1 } }, [1, 2, 4],
                [Candidate("a", 1, 0), Candidate("b", 2, 1000), secondGrid]),
        ];

        var result = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
        Assert.All(result, decision =>
        {
            Assert.Equal(2, decision.Line.ReferenceFaceCount);
            Assert.Equal(2, decision.Line.DuplicateFaces);
            Assert.Equal(3, decision.References.Selected.Faces.Count);
        });

    }

    [Fact]
    public void GridOnlyLinesStayAndAreNotFullDuplicates()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 0, 0, 0, 0),
        };
        var grid = Candidate("grid", 1, 0) with { Pick = new DimensionFacePick(0, 1000, 0, 1, IsGrid: true) };
        DimensionReferenceSelection.Input[] inputs =
            [new(line, [1], [grid]), new(line with { TraceId = 2, Score = line.Score.Value with { Gap = 1 } }, [1], [grid])];

        var result = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.All(result, decision =>
        {
            Assert.Null(decision.Removal);
            Assert.Equal(0, decision.Line.ReferenceFaceCount);
            Assert.Equal(0, decision.Line.DuplicateFaces);
            Assert.Empty(decision.Line.DuplicateWith);
            Assert.Single(decision.References.Selected.Faces);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GridDoesNotEnterFaceCoverageSets(bool extraIsGrid)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 0, 0, 0, 0),
        };
        var extra = Candidate("extra", 2, 3000) with { Pick = new DimensionFacePick(100, 1000, 3000, 2, IsGrid: extraIsGrid) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1], [Candidate("a", 1, 0), Candidate("b", 1, 1000)]),
            new(line with { TraceId = 2 }, [1, 2], [Candidate("a", 1, 0), Candidate("x", 1, 2000), extra]),
            new(line with { TraceId = 3 }, [1, 2], [Candidate("b", 1, 1000), Candidate("y", 1, 4000), extra]),
        ];

        var result = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.NotNull(result[0].Removal);
        Assert.Equal(extraIsGrid ? 2 : 3, result[1].Line.ReferenceFaceCount);
        Assert.Null(result[1].Removal);
        Assert.Null(result[2].Removal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchKeepsRemovedLinesInSnapshotAndPreparesBothGroups(bool filterEnabled)
    {
        var room = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            PerpendicularOnly = true,
            StrippedIds = [2],
            Score = new DimLineScore(0, 0, 0, 1000),
        };
        var perimeter = room with { TraceId = 10, StrippedIds = [], Score = new DimLineScore(1, 0, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(room, [1], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(perimeter, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 1, filterEnabled);

        Assert.Equal([20, 10], batch.Lines.Select(item => item.Line.TraceId));
        Assert.Equal(filterEnabled ? [] : new[] { 20 }, batch.Rooms.Select(line => line.TraceId));
        Assert.Equal([10], batch.Perimeter.Select(line => line.TraceId));
        Assert.All(batch.Lines, item =>
        {
            Assert.Equal([0, 1], item.References.Selected.Faces);
            Assert.Equal(2, item.Line.DuplicateFaces);
            Assert.Equal(2, item.Line.ReferenceFaceCount);
        });
        Assert.True(batch.Lines[0].References.Selected.UsesParallelFallback);
        Assert.NotNull(batch.Lines[0].Removal);
        Assert.Equal([10], batch.Lines[0].Line.DuplicateWith);
    }

    [Fact]
    public void PreparedMissingReasonsFollowSelectedHostsAndDoNotChangeInput()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 0, 1000),
        };
        var miss = new Dictionary<long, string> { [1] = "noface", [4] = "thin", [99] = "gone" };
        var input = new DimensionReferenceSelection.Input(line, [1, 2, 3, 4],
            [Candidate("a", 1, 0), Candidate("near", 2, 10, thickness: 200), Candidate("b", 3, 1000)]) { Miss = miss };

        var result = Assert.Single(DimensionReferenceSelection.SelectLinesAndReferences([input], 1, false).Lines);

        Assert.Equal([0, 2], result.References.Selected.Faces);
        Assert.Equal("near", result.Miss[2]);
        Assert.Equal("thin", result.Miss[4]);
        Assert.False(result.Miss.ContainsKey(1));
        Assert.False(result.Miss.ContainsKey(99));
        Assert.Equal(3, miss.Count);
        Assert.Equal("noface", miss[1]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingEndsReasonWinsRegardlessOfFaceOrderAndSelectedHostClearsReasons(bool endsFirst)
    {
        long[] hosts = [1, 1, 2, 2, 3, 4];
        string?[] dropped = [null, "ends", endsFirst ? "ends" : "near", endsFirst ? "near" : "ends", null, "near"];
        var miss = new Dictionary<long, string> { [1] = "noface", [2] = "near", [3] = "gone", [4] = "thin" };

        DimensionReferenceSelection.UpdateMissing(hosts, [0], dropped, miss, static id => id);

        Assert.False(miss.ContainsKey(1));
        Assert.Equal("ends", miss[2]);
        Assert.Equal("gone", miss[3]);
        Assert.Equal("thin", miss[4]);
    }

    [Fact]
    public void Stage12KeepsEachLinesOwnFacesAndRetainsCrossingAndCornerMetadata()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 0, 1000),
            Adopted = new Dictionary<long, string> { [2] = "corner" },
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("shared", 1, 0), Candidate("own", 2, 1000)]),
            new(line, [1, 3], [Candidate("shared", 1, 0, true), Candidate("other", 3, 2000)]),
        ];
        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);
        Assert.All(decisions, decision => Assert.Equal([0, 1], decision.References.Selected.Faces));
        Assert.All(decisions, decision => Assert.Empty(decision.References.ExcludedFaces));
        Assert.Equal(["shared"], decisions[1].Line.CrossingFaceReferences);
        Assert.Equal(["own"], decisions[0].Line.CornerFaceReferences);
    }

    [Fact]
    public void InteriorCrossedWallFaceIsNotDiscardedByNearbyFace()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3, 4],
            [Candidate("start", 1, 0), Candidate("wall", 2, 1000, true, 200, WitnessHost.Crossing),
             Candidate("near", 3, 1010, false, 50), Candidate("end", 4, 2000)])];
        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];
        Assert.Contains(1, decision.Selected.Faces);
    }

    [Fact]
    public void InteriorLongitudinalWallFaceCanBeDiscardedByNearbyFace()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3, 4],
            [Candidate("start", 1, 0), Candidate("wall", 2, 1000, true, 200, WitnessHost.Along),
             Candidate("near", 3, 1010, false, 50), Candidate("end", 4, 2000)])];
        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];
        Assert.DoesNotContain(1, decision.Selected.Faces);
        Assert.Contains(2, decision.Selected.Faces);
    }

    [Fact]
    public void AbuttingCrossingWallFacesNeverBecomeZeroLengthSegment()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3, 4],
            [Candidate("start", 1, 0), Candidate("a", 2, 1000, true, 200, WitnessHost.Crossing),
             Candidate("b", 3, 1000, true, 100, WitnessHost.Crossing), Candidate("end", 4, 2000)])];

        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];

        Assert.Equal(["start", "b", "end"], decision.Selected.Faces.Select(index => inputs[0].Faces[index].Key));
    }

    private static DimensionReferenceSelection.Face Candidate(string key, long id, double along, bool crosses = false, double thickness = 100, WitnessHost host = WitnessHost.Other)
    {
        var pick = new DimensionFacePick(thickness, 1000, along, id);
        return new DimensionReferenceSelection.Face(key, id, pick, crosses) { Host = host };
    }

    private static List<string> Select(Face[] faces, IReadOnlyList<long> ids, IReadOnlyList<string> excluded)
    {
        Face[] requested = [.. faces.Where(face => ids.Contains(face.Id))];
        DimensionFacePick[] picks = [.. requested.Select(static face => new DimensionFacePick(100, 1000, face.Along, face.Id))];
        bool[] mask = [.. requested.Select(face => excluded.Contains(face.Key))];
        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(picks, 30, excluded: mask);
        return [.. kept.Select(index => requested[index].Key)];
    }

    [Fact]
    public void SuppliedEmptyFacesWithoutFallbackStayEmptyWithoutCollection()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, []);
        var primaryFaces = new List<string>();
        List<string> Collect(IReadOnlyList<long> ids)
        {
            string requested = string.Join(",", ids);
            string message = "Первичные грани уже собраны: повторный обход не нужен, Id=" + requested;
            Assert.Fail(message);
            return [];
        }

        DimensionReferenceSelection.Result<string> selected = DimensionReferenceSelection.CollectSelectedReferences(line, [1], Collect, primaryFaces);

        Assert.Same(primaryFaces, selected.Faces);
        Assert.Empty(selected.Faces);
        Assert.False(selected.UsesParallelFallback);
    }
}
