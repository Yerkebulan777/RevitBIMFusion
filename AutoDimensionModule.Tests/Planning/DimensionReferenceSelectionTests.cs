using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionReferenceSelectionTests
{
    [Fact]
    public void PlacementRemembersWallsOfOpposingDuplicate()
    {
        DimLine winner = MergeAxisScoreTests.Line(11, 0, length: 2000) with { Score = new DimLineScore(1, 0, 1000) };
        DimLine donor = MergeAxisScoreTests.Line(12, 0, -1, 2000) with { Score = new DimLineScore(0, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(winner, [1, 11], [Candidate("a", 1, 0), Candidate("b", 11, 400)]),
            new(donor, [1, 12], [Candidate("a", 1, 0), Candidate("c", 12, 600)]),
        ];
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(1, -1, 0), XYZ.BasisY, 1.2, 0.1, 11),
            new(new XYZ(2, 1, 0), XYZ.BasisY, 2, 0.1, 12),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, 2, true, wallAxes: walls.ToLookup(w => w.HostId));
        DimLine kept = Assert.Single(batch.Rooms);
        Assert.Contains(12L, kept.BoundaryRawIds);
        Assert.StartsWith("side-segment", RoomMergePair.GetPlacementWallRejection(kept with { PerpOffset = 0.8 }, walls));
    }

    [Fact]
    public void ScoredLineWithNewCrossingWallIsEvaluated()
    {
        var scored = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            OwnBoundaryElementIds = [new ElementId(1)], Score = new DimLineScore(0.4, 0.5, 1000),
        };
        DimLine line = scored.WithCrossingWalls([2], new Dictionary<long, XYZ> { [2] = XYZ.BasisY });
        Assert.Contains(2L, line.BoundaryRawIds);

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(
            [new(line, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000, true)])], 1, filterEnabled: false, selectDuplicates: false);

        Assert.Equal(scored.Score!.Value.Gap, Assert.Single(batch.Rooms).Score!.Value.Gap);
    }

    [Fact]
    public void WinnerRemovedLaterKeepsItsScoreForTheJournal()
    {
        DimLine Scored(int trace, double score, long id) => new(XYZ.BasisX, XYZ.BasisY, 0, 20, 0, [])
        {
            TraceId = trace, Score = new DimLineScore(score, 0, 1000), OwnBoundaryElementIds = [new ElementId(id)],
        };
        DimensionReferenceSelection.Face[] faces = [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("c", 3, 2000)];
        DimensionReferenceSelection.Input[] inputs =
        [
            new(Scored(1, -1, 99), [1, 2, 3], faces),
            new(Scored(2, -0.5, 1), [1, 2, 3], faces),
            new(Scored(3, 1, 1) with { AlongMax = 8 }, [1, 2, 4], [faces[0], faces[1], Candidate("d", 4, 1500)]),
            new(Scored(4, 1, 3) with { AlongMin = 2 }, [2, 3, 5], [.. new[] { faces[1], faces[2], Candidate("e", 5, 2600) }
                .Select(face => face with { AlongMm = face.AlongMm - RevitUtils.Helpers.UnitManager.FootToMm(2) })]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, inputs.Length, filterEnabled: true);

        Assert.Equal([1], batch.Lines[0].Removal!.Value.CoveringLines);
        Assert.NotNull(batch.Lines[1].Removal);
        Assert.Contains(99L, batch.Lines[1].Line.BoundaryRawIds);
        Assert.NotNull(batch.Lines[1].Line.Score);
    }

    [Fact]
    public void MatchedActiveFaceKeepsMainWallId()
    {
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20, Score = new DimLineScore(0, 0, 1000), OwnBoundaryElementIds = [new ElementId(3)],
        };
        var winner = loser with { TraceId = 10, Score = new DimLineScore(1, 0, 1000), OwnBoundaryElementIds = [] };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [1, 3], [Candidate("a", 1, 0), Candidate("far", 3, 1000)]),
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];
        PlanWallAxes.Axis[] axes = [new(new XYZ(0, 6, 0), XYZ.BasisX, 10, 0, 3)];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, 2, true, wallAxes: axes.ToLookup(w => w.HostId));

        DimLine kept = Assert.Single(batch.Rooms);
        Assert.Contains(3L, kept.BoundaryRawIds);
        Assert.DoesNotContain("far", kept.ReferenceKeys);
    }

    [Theory]
    [InlineData(3000, 0, true)]
    [InlineData(-3000, 0, true)]
    [InlineData(3001, 0, false)]
    [InlineData(-3001, 0, false)]
    [InlineData(0, 2000, true)]
    [InlineData(0, 2001, false)]
    [InlineData(0, 3699, false)]
    [InlineData(0, 3700, false)]
    [InlineData(0, 3969, false)]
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
            Score = new DimLineScore(0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(line with { AlongMin = start, AlongMax = start + end, PerpOffset = gap, TraceId = 2,
                Score = new DimLineScore(1, 0, 1000) },
                // Face positions are measured from each line's start: the same physical faces sit startMm earlier on the shifted line.
                [1, 2], [Candidate("a", 1, -startMm), Candidate("b", 2, 1000 - startMm)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Equal(neighbours, decisions[0].Removal is not null);
        Assert.All(decisions, decision => Assert.Equal(neighbours ? 2 : 0, decision.Line.DuplicateFaces));
        Assert.Equal(neighbours ? [2] : Array.Empty<int>(), decisions[0].Line.DuplicateWith);
    }

    [Theory]
    [InlineData(3000)]
    [InlineData(3001)]
    public void CrossingMetadataNeverStripsAnotherLinesFaces(double gapMm)
    {
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(gapMm);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 1000),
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
        // Neighbouring lines within 3000 mm share one host face.
        Assert.Equal(gapMm == 3000 ? 1 : 0, decisions[0].Line.DuplicateFaces);
    }

    [Fact]
    public void DensityUsesFaceCentersInsteadOfClippedSelectionPositions()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0.4, 0.5, 1000, CollisionCount: 4) { MeanDensity = 0.6, OwnWall = -0.2 },
        };
        DimensionReferenceSelection.Input input = new(line, [1, 2],
            [Candidate("a", 1, 0) with { AlongMm = 100.25 }, Candidate("b", 2, 1000) with { AlongMm = 130.25 }]);

        var result = Assert.Single(DimensionReferenceSelection.EvaluateLineCandidates([input]));
        DimLineScore score = result.Line.Score!.Value;

        Assert.Equal(30, score.DensityStepMm);
        Assert.Equal(1, score.CrowdedCount);
        // One 30 mm segment: MeanDensity is re-measured on the selected faces too (≤ MeanSegmentWorstMm → −1).
        Assert.Equal(line.Score!.Value with { DensityStepMm = 30, CrowdedCount = 1, MeanDensity = -1 }, score);
        Assert.Equal(1000, input.Line.Score!.Value.DensityStepMm);
    }

    [Fact]
    public void SelectionRefreshClearsAndRestoresBothDensityFactors()
    {
        DimLine line = MergeAxisScoreTests.Line(11, 0, length: 2000) with
        {
            Score = new DimLineScore(1, 0, 1000) { MeanDensity = 1 },
        };
        var single = new DimensionReferenceSelection.Input(line, [1], [Candidate("a", 1, 0)]);
        DimLine empty = Assert.Single(DimensionReferenceSelection.EvaluateLineCandidates([single])).Line;
        Assert.Equal(0, empty.Score!.Value.StepDensity);
        Assert.Equal(0, empty.Score.Value.MeanDensity);
        var pair = new DimensionReferenceSelection.Input(empty, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]);
        DimLine restored = Assert.Single(DimensionReferenceSelection.EvaluateLineCandidates([pair])).Line;
        Assert.Equal(1, restored.Score!.Value.StepDensity);
        Assert.Equal(1, restored.Score.Value.MeanDensity);
    }

    [Fact]
    public void SelectedFacesRefreshDensityBeforeComparingIdenticalFaceSets()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 10, CrowdedCount: 1, CollisionCount: 4),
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
        // One 1000 mm dimension is not short, so it forms no row and the step is infinite.
        Assert.All(decisions, decision => Assert.True(double.IsPositiveInfinity(decision.Line.Score!.Value.DensityStepMm)));
        Assert.All(decisions, decision => Assert.Equal(0, decision.Line.Score!.Value.CrowdedCount));
        Assert.Equal(4, decisions[0].Line.Score!.Value.CollisionCount);
        Assert.Equal(5, decisions[1].Line.Score!.Value.CollisionCount);
    }

    [Fact]
    public void EvaluationKeepsOriginalFacesAndSharedDiagnostics()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 1,
            Score = new DimLineScore(0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("shared", 1, 0), Candidate("own", 2, 1000)]),
            new(line with { TraceId = 2 }, [1, 3], [Candidate("shared", 1, 0, true), Candidate("cross", 3, 2000)]),
        ];

        var decisions = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Equal([0, 1], decisions[0].References.Selected.Faces);
        Assert.Empty(decisions[0].References.ExcludedFaces);
        Assert.True(double.IsPositiveInfinity(decisions[0].Line.Score!.Value.DensityStepMm));
        Assert.Equal(["shared"], decisions[1].References.CrossingFaces);
        Assert.All(decisions, decision => Assert.Null(decision.Removal));
        // The shared face is the same host at the same position: one host duplicate is enough for the diagnostics.
        Assert.All(decisions, decision => Assert.Equal(1, decision.Line.DuplicateFaces));
        Assert.Equal([2], decisions[0].Line.DuplicateWith);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnselectedCrossingFaceCannotTakeReferenceFromOtherLine(bool suppressedByNearFace)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("f", 1, 0), Candidate("u", 2, 1000)]),
            suppressedByNearFace
                ? new(line, [1, 3, 4], [Candidate("f", 1, 0, true), Candidate("p", 3, 10, weight: BoundaryWeight.Brickwork), Candidate("q", 4, 1000)])
                : new(line, [3, 4], [Candidate("f", 1, 0, true), Candidate("p", 3, 1000), Candidate("q", 4, 2000)]),
        ];

        DimensionReferenceSelection.Decision[] decisions = DimensionReferenceSelection.PrepareReferenceDecisions(inputs);

        Assert.Equal(2, decisions.Length);
        Assert.Equal(["f", "u"], decisions[0].Selected.Faces.Select(index => inputs[0].Faces[index].Key));
        Assert.Empty(decisions[0].ExcludedFaces);
        Assert.Empty(decisions[1].CrossingFaces);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnotherLinesCrossingFaceCannotStripFaces(bool otherCrosses)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("x", 1, 0), Candidate("u", 2, 1000)]),
            new(line, [1, 5], [Candidate("x", 1, 0, true), Candidate("b", 5, 4000)]),
            new(line, [3, 6], [Candidate("y", 3, 2000, true), Candidate("c", 6, 5000)]),
            new(line, [4, 7], [Candidate("z", 4, 3000, otherCrosses), Candidate("d", 7, 6000)]),
        ];

        DimensionReferenceSelection.Decision[] decisions = DimensionReferenceSelection.PrepareReferenceDecisions(inputs);

        Assert.Equal(4, decisions.Length);
        Assert.Equal(["x", "u"], decisions[0].Selected.Faces.Select(index => inputs[0].Faces[index].Key));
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
        var score = new DimLineScore(0, 0, 0, 0, 0);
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
            Score = new DimLineScore(0, 0, 0, 0, 0),
        };
        var grid = Candidate("grid", 1, 0) with { Pick = new DimensionFacePick(0, 1000, 0, 1, IsGrid: true) };
        DimensionReferenceSelection.Input[] inputs =
            [new(line, [1], [grid]), new(line with { TraceId = 2, Score = line.Score.Value with { Gap = 1 } }, [1], [grid])];

        var result = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.All(result, decision =>
        {
            Assert.Null(decision.Removal);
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
            Score = new DimLineScore(0, 0, 0, 0, 0),
        };
        // Hosts differ between lines, so only geometric duplicates count (one is never enough).
        var extra2 = Candidate("extra", 2, 3000) with { Pick = new DimensionFacePick(100, 1000, 3000, 2, IsGrid: extraIsGrid) };
        var extra3 = Candidate("extra", 3, 3000) with { Pick = new DimensionFacePick(100, 1000, 3000, 3, IsGrid: extraIsGrid) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1], [Candidate("a", 1, 0), Candidate("b", 1, 1000)]),
            new(line with { TraceId = 2 }, [11, 2], [Candidate("a", 11, 0), Candidate("x", 11, 2000), extra2]),
            new(line with { TraceId = 3 }, [12, 3], [Candidate("b", 12, 1000), Candidate("y", 12, 4000), extra3]),
        ];

        var result = DimensionReferenceSelection.EvaluateLineCandidates(inputs);

        Assert.Null(result[0].Removal);
        Assert.Null(result[1].Removal);
        Assert.Null(result[2].Removal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchExcludesPerimeterFromDuplicateSelectionAndPreparesBothGroups(bool filterEnabled)
    {
        var room = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var perimeter = room with { TraceId = 10, Score = new DimLineScore(1, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(room, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(perimeter, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 1, filterEnabled);

        Assert.Equal([20, 10], batch.Lines.Select(item => item.Line.TraceId));
        Assert.Equal([20], batch.Rooms.Select(line => line.TraceId));
        Assert.Equal([10], batch.Perimeter.Select(line => line.TraceId));
        Assert.All(batch.Lines, item =>
        {
            Assert.Equal([0, 1], item.References.Selected.Faces);
            Assert.Null(item.Removal);
            Assert.Equal(0, item.Line.DuplicateFaces);
            Assert.Empty(item.Line.DuplicateWith);
        });
    }

    [Fact]
    public void IdenticalFacesExtendTheShorterWinnerOnItsOwnAxis()
    {
        double Ft(double mm) => UnitManager.MmToFoot(mm);
        var winner = new DimLine(XYZ.BasisX, XYZ.BasisY.Negate(), Ft(500), Ft(1500), Ft(-1000), [])
        {
            TraceId = 1,
            Score = new DimLineScore(1, 0, 1000),
        };
        var loser = winner with
        {
            TraceId = 2,
            AlongMin = 0,
            AlongMax = Ft(2000),
            PerpOffset = Ft(-500),
            Score = new DimLineScore(0, 0, 1000),
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(loser, [1, 2], [Candidate("a", 1, 500), Candidate("b", 2, 1500)]),
        ];

        DimLine kept = Assert.Single(DimensionReferenceSelection.SelectLinesAndReferences(inputs, 2, true).Rooms);

        Assert.Equal(1, kept.TraceId);
        Assert.Equal(Ft(-1000), kept.PerpOffset, 1e-9);
        Assert.Equal(-1, kept.ShiftNormal.Y);
        Assert.Equal(0, UnitManager.FootToWholeMm(kept.AlongMin));
        Assert.Equal(2000, UnitManager.FootToWholeMm(kept.AlongMax));
        Assert.Equal(["a", "b"], kept.ReferenceKeys);
    }

    [Fact]
    public void PerimeterDoesNotParticipateInDuplicateSelectionWhileRoomsDeduplicate()
    {
        var loserRoom = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var winnerRoom = loserRoom with { TraceId = 21, Score = new DimLineScore(1, 0, 1000) };
        var perimeter = loserRoom with { TraceId = 10, Score = new DimLineScore(5, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loserRoom, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(winnerRoom, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(perimeter, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 2, filterEnabled: true);

        Assert.NotNull(batch.Lines[0].Removal);
        Assert.Null(batch.Lines[1].Removal);
        Assert.Null(batch.Lines[2].Removal);
        Assert.Equal([21], batch.Rooms.Select(line => line.TraceId));
        Assert.Equal([10], batch.Perimeter.Select(line => line.TraceId));
        Assert.Equal([21], batch.Lines[0].Line.DuplicateWith);
        Assert.Empty(batch.Lines[2].Line.DuplicateWith);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SimilarLoserGivesItsUniqueFaceHostToWinner(bool filterEnabled)
    {
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var winner = loser with { TraceId = 10, Score = new DimLineScore(1, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u", 3, 2000)]),
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 2, filterEnabled);

        Assert.True(batch.Lines[0].Removal!.Value.Similar);
        Assert.Equal(filterEnabled, batch.Lines[1].Line.Adopted.ContainsKey(3));
        Assert.Equal(filterEnabled ? new[] { 10 } : [20, 10], batch.Rooms.Select(line => line.TraceId));
    }

    [Theory]
    [InlineData(2050, 2065)]
    [InlineData(1900, 2000)]
    [InlineData(1590, 2000)]
    public void WinnerCoversLongerDonorAndAnyTransferredFaceBeyondTheCombinedSpan(double faceMm, double expectedEndMm)
    {
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, RevitUtils.Helpers.UnitManager.MmToFoot(2000), 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var winner = loser with { TraceId = 10, AlongMax = RevitUtils.Helpers.UnitManager.MmToFoot(1600), Score = new DimLineScore(1, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u", 3, faceMm, host: WitnessHost.Crossing)]),
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 2, filterEnabled: true);

        Assert.NotNull(batch.Lines[0].Removal);
        Assert.True(batch.Lines[1].Line.Adopted.ContainsKey(3));
        Assert.Equal(expectedEndMm, RevitUtils.Helpers.UnitManager.FootToMm(batch.Lines[1].Line.AlongMax), 3);
        Assert.Equal(0, batch.Lines[1].Line.AlongMin);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WinnerTakesBothCrossingAndAlongFacesAndIds(bool along)
    {
        WitnessHost host = along ? WitnessHost.Along : WitnessHost.Crossing;
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(2), new ElementId(3)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [3] = new(BoundaryWeight.Insulation, "insulation"),
            },
        };
        var winner = loser with
        {
            TraceId = 10,
            Score = new DimLineScore(1, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(2)],
            Weight = BoundaryWeight.Auxiliary,
            HostId = 1,
            PerpendicularOnly = true,
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.Auxiliary, "aux"),
            },
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u", 3, 2000, host: host)]),
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 2, filterEnabled: true);

        Assert.NotNull(batch.Lines[0].Removal);
        Assert.True(batch.Lines[1].AdoptedFromDuplicate);
        Assert.Equal([(0, 2)], batch.Lines[1].TransferredFaces);
        Assert.True(batch.Lines[1].Line.Adopted.ContainsKey(3));
        Assert.Equal("dup", batch.Lines[1].Line.Adopted[3]);
        Assert.False(batch.Lines[1].Line.PerpendicularOnly);
        Assert.Equal(BoundaryWeight.Insulation, batch.Lines[1].Line.Weight);
        Assert.Equal(3, batch.Lines[1].Line.HostId);
    }

    [Fact]
    public void SameFacesDuplicateTransfersBoundaryIdsVotesAndWeightToWinner()
    {
        RoomRef[] sharedRoom = [new RoomRef(new ElementId(100), 10)];
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, sharedRoom)
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(11), new ElementId(12)],
            Weight = BoundaryWeight.Insulation,
            HostId = 11,
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [11] = new(BoundaryWeight.Insulation, "ins"),
                [12] = new(BoundaryWeight.Insulation, "ins"),
            },
        };
        var winner = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, sharedRoom)
        {
            TraceId = 10,
            Score = new DimLineScore(1, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(1)],
            Weight = BoundaryWeight.Auxiliary,
            HostId = 1,
            PerpendicularOnly = true,
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.Auxiliary, "aux"),
            },
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [11, 12], [Candidate("l1", 11, 0), Candidate("l2", 12, 1000)]),
            new(winner, [1, 2], [Candidate("w1", 1, 0), Candidate("w2", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 2, filterEnabled: true);

        Assert.True(Assert.IsType<DuplicateLineFilter.Removal>(batch.Lines[0].Removal).SameFaces);
        Assert.True(batch.Lines[1].AdoptedFromDuplicate);
        Assert.Empty(batch.Lines[1].TransferredFaces);
        Assert.True(batch.Lines[1].Line.Adopted.ContainsKey(11));
        Assert.True(batch.Lines[1].Line.Adopted.ContainsKey(12));
        Assert.False(batch.Lines[1].Line.PerpendicularOnly);
        Assert.Equal(BoundaryWeight.Insulation, batch.Lines[1].Line.Weight);
        Assert.Equal(11, batch.Lines[1].Line.HostId);
    }

    [Fact]
    public void MultipleSimilarLosersDoNotDuplicateTransferredFaceOnWinner()
    {
        var loser1 = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var loser2 = loser1 with { TraceId = 21 };
        var winner = loser1 with { TraceId = 10, Score = new DimLineScore(1, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser1, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u1", 3, 2000, host: WitnessHost.Along)]),
            new(loser2, [1, 2, 4], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u2", 4, 2000, host: WitnessHost.Along)]),
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 3, filterEnabled: true);

        Assert.NotNull(batch.Lines[0].Removal);
        Assert.NotNull(batch.Lines[1].Removal);
        Assert.Null(batch.Lines[2].Removal);
        Assert.Single(batch.Lines[2].TransferredFaces);
        Assert.True(batch.Lines[2].Line.Adopted.ContainsKey(3));
        Assert.True(batch.Lines[2].Line.Adopted.ContainsKey(4));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultiSupporterCoverageTransfersIdsVotesAndWeightToCoveringLines(bool far)
    {
        RoomRef[] sharedRoom = [new RoomRef(new ElementId(100), 10)];
        double end = UnitManager.MmToFoot(4000);
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, end, 0, sharedRoom)
        {
            TraceId = 10,
            Score = new DimLineScore(1, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(101), new ElementId(102), new ElementId(103)],
            Weight = BoundaryWeight.Insulation,
            HostId = 101,
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [101] = new(BoundaryWeight.Insulation, "ins"),
                [102] = new(BoundaryWeight.Insulation, "ins"),
                [103] = new(BoundaryWeight.Insulation, "ins"),
            },
        };
        var leftSupporter = new DimLine(XYZ.BasisX, XYZ.BasisY, UnitManager.MmToFoot(-1000), UnitManager.MmToFoot(2000), UnitManager.MmToFoot(100), sharedRoom)
        {
            TraceId = 20,
            Score = new DimLineScore(2, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(201)],
            Weight = BoundaryWeight.Auxiliary,
            HostId = 201,
            PerpendicularOnly = true,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [201] = new(BoundaryWeight.Auxiliary, "aux") },
        };
        var rightSupporter = new DimLine(XYZ.BasisX, XYZ.BasisY, UnitManager.MmToFoot(1500), UnitManager.MmToFoot(5000), UnitManager.MmToFoot(300), sharedRoom)
        {
            TraceId = 30,
            Score = new DimLineScore(2, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(301)],
            Weight = BoundaryWeight.Auxiliary,
            HostId = 301,
            PerpendicularOnly = true,
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [301] = new(BoundaryWeight.Auxiliary, "aux") },
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [101, 102, 103], [Candidate("l0", 101, 0), Candidate("l1", 102, 4000)]),
            new(leftSupporter, [201, 202], [Candidate("w0", 201, 1000), Candidate("w1", 202, 500)]),
            new(rightSupporter, [301, 302], [Candidate("e0", 301, 2500), Candidate("e1", 302, 3500)]),
        ];

        PlanWallAxes.Axis[] axes = far ? [new(new XYZ(0, -5, 0), XYZ.BasisX, 10, 0, 101)] : [];
        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, 3, true, wallAxes: axes.ToLookup(w => w.HostId));

        Assert.Equal([1, 2], Assert.IsType<DuplicateLineFilter.Removal>(batch.Lines[0].Removal).CoveringLines);
        Assert.Null(batch.Lines[1].Removal);
        Assert.Null(batch.Lines[2].Removal);
        Assert.True(batch.Lines[1].AdoptedFromDuplicate);
        Assert.True(batch.Lines[2].AdoptedFromDuplicate);
        Assert.True(batch.Lines[1].Line.Adopted.ContainsKey(101));
        Assert.True(batch.Lines[1].Line.Adopted.ContainsKey(103));
        Assert.True(batch.Lines[2].Line.Adopted.ContainsKey(102));
        Assert.False(batch.Lines[1].Line.PerpendicularOnly);
        Assert.False(batch.Lines[2].Line.PerpendicularOnly);
        Assert.Equal(BoundaryWeight.Insulation, batch.Lines[1].Line.Weight);
        Assert.Equal(BoundaryWeight.Insulation, batch.Lines[2].Line.Weight);
    }

    [Fact]
    public void CascadingCoverageRemovalTransfersIdsToSurvivingSupporters()
    {
        RoomRef[] sharedRoom = [new RoomRef(new ElementId(100), 10)];
        // Line E (index 0) is ordered BEFORE Line A (index 1).
        // E covers A together with C, and then E itself is covered by C and D.
        // All IDs from both E and A must land on surviving C/D rather than on removed E.
        var lineE = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(5000), 0, sharedRoom)
        {
            TraceId = 1,
            Score = new DimLineScore(5, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(10)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [10] = new(BoundaryWeight.Brickwork, "brk") },
        };
        var lineA = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(4000), UnitManager.MmToFoot(100), sharedRoom)
        {
            TraceId = 2,
            Score = new DimLineScore(10, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(20), new ElementId(21)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [20] = new(BoundaryWeight.Insulation, "ins"),
                [21] = new(BoundaryWeight.Insulation, "ins"),
            },
        };
        var lineC = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(6000), UnitManager.MmToFoot(200), sharedRoom)
        {
            TraceId = 3,
            Score = new DimLineScore(1, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(30)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [30] = new(BoundaryWeight.Auxiliary, "aux") },
        };
        var lineD = new DimLine(XYZ.BasisX, XYZ.BasisY, UnitManager.MmToFoot(1000), UnitManager.MmToFoot(6000), UnitManager.MmToFoot(200), sharedRoom)
        {
            TraceId = 4,
            Score = new DimLineScore(1, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(40)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote> { [40] = new(BoundaryWeight.Auxiliary, "aux") },
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            // E has faces at 0, 2000, 3000; A has faces at 0, 1000, 2000; C has 0, 1000, 5000; D has 1000, 2000, 3000 (from start=1000 -> 0, 1000, 2000)
            new(lineE, [10], [Candidate("e0", 10, 0), Candidate("e2", 10, 2000), Candidate("e3", 10, 3000)]),
            new(lineA, [20, 21], [Candidate("a0", 20, 0), Candidate("a1", 21, 1000), Candidate("a2", 20, 2000)]),
            new(lineC, [30], [Candidate("c0", 30, 0), Candidate("c1", 30, 1000), Candidate("c5", 30, 5000)]),
            new(lineD, [40], [Candidate("d2", 40, 1000), Candidate("d3", 40, 2000), Candidate("d4", 40, 3000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 4, filterEnabled: true);

        Assert.NotNull(batch.Lines[0].Removal);
        Assert.NotNull(batch.Lines[1].Removal);
        Assert.Null(batch.Lines[2].Removal);
        Assert.Null(batch.Lines[3].Removal);
        HashSet<long> survivingAdopted = [.. batch.Lines[2].Line.Adopted.Keys, .. batch.Lines[3].Line.Adopted.Keys];
        Assert.Contains(10L, survivingAdopted);
        Assert.Contains(20L, survivingAdopted);
        Assert.Contains(21L, survivingAdopted);
    }

    [Fact]
    public void SkippingDuplicateSelectionKeepsReferencesAndDiagnosticsWithoutRemovals()
    {
        var room = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var perimeter = room with { TraceId = 10, Score = new DimLineScore(1, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(room, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
            new(perimeter, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(inputs, roomCount: 1, filterEnabled: true, selectDuplicates: false);

        Assert.All(batch.Lines, item =>
        {
            Assert.Null(item.Removal);
            Assert.Equal([0, 1], item.References.Selected.Faces);
            Assert.Equal(2, item.Line.DuplicateFaces);
        });
        Assert.Equal([20], batch.Rooms.Select(line => line.TraceId));
    }

    [Fact]
    public void PreparedMissingReasonsFollowSelectedHostsAndDoNotChangeInput()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 1000),
        };
        var miss = new Dictionary<long, string> { [1] = "noface", [4] = "thin", [99] = "gone" };
        var input = new DimensionReferenceSelection.Input(line, [1, 2, 3, 4],
            [Candidate("a", 1, 0, weight: BoundaryWeight.Insulation), Candidate("near", 2, 10), Candidate("b", 3, 1000)]) { Miss = miss };

        var result = Assert.Single(DimensionReferenceSelection.SelectLinesAndReferences([input], 1, false).Lines);

        Assert.Equal([0, 2], result.References.Selected.Faces);
        Assert.Equal("near@10/t100 vs 1+-10", result.Miss[2]);
        Assert.Equal("thin", result.Miss[4]);
        Assert.False(result.Miss.ContainsKey(1));
        Assert.False(result.Miss.ContainsKey(99));
        Assert.Equal(3, miss.Count);
        Assert.Equal("noface", miss[1]);
    }

    [Fact]
    public void SelectedLineOwnsItsFaceKeysAndMissNotes()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 1000),
        };
        var miss = new Dictionary<long, string> { [4] = "thin" };
        var input = new DimensionReferenceSelection.Input(line, [1, 2, 3, 4],
            [Candidate("a", 1, 0, weight: BoundaryWeight.Insulation), Candidate("near", 2, 10), Candidate("b", 3, 1000)]) { Miss = miss };

        var batch = DimensionReferenceSelection.SelectLinesAndReferences([input], 1, false);

        DimLine owned = Assert.Single(batch.Rooms);
        Assert.Equal(["a", "b"], owned.ReferenceKeys);
        Assert.Equal("thin", owned.ReferenceMiss[4]);
        Assert.Same(owned, batch.Lines[0].Line);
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

        Assert.Equal("face-ends", miss[1]);
        Assert.Equal("ends", miss[2]);
        Assert.Equal("gone", miss[3]);
        Assert.Equal("thin", miss[4]);
    }

    [Fact]
    public void PartialMissNamesLostFaceNeighboursAndOwnSibling()
    {
        DimensionReferenceSelection.Face[] faces =
        [
            new("a0", 5222099, new DimensionFacePick(50, 900, 125, 5222099), false),
            new("a1", 5222099, new DimensionFacePick(50, 900, 175.4, 5222099), false),
            new("b", 5221821, new DimensionFacePick(200, 900, 190, 5221821), false),
            new("far", 5224096, new DimensionFacePick(200, 900, 900, 5224096), false),
        ];
        string?[] dropped = [null, "near", null, null];
        var selected = new DimensionReferenceSelection.Result([5222099, 5221821, 5224096], [0, 2, 3]);
        var original = new DimensionReferenceSelection.Result([5222099, 5221821, 5224096], [0, 1, 2, 3]);
        var decision = new DimensionReferenceSelection.Decision(original, selected, [], [], dropped);
        var miss = new Dictionary<long, string>();

        DimensionReferenceSelection.UpdateMissing(faces, selected.Faces, dropped, miss, static face => face.RawId);
        DimensionReferenceSelection.AnnotatePartialMisses(faces, decision, miss);

        Assert.Equal("face-near@175/t50 vs 5221821+15 own +-50/t50", miss[5222099]);
        Assert.False(miss.ContainsKey(5221821));
    }

    [Fact]
    public void PartialMissWithoutNeighbourSaysSo()
    {
        DimensionReferenceSelection.Face[] faces =
        [
            new("a0", 7, new DimensionFacePick(50, 900, 0, 7), false),
            new("a1", 7, new DimensionFacePick(50, 900, 50, 7), false),
        ];
        string?[] dropped = [null, "near"];
        var selected = new DimensionReferenceSelection.Result([7], [0]);
        var decision = new DimensionReferenceSelection.Decision(new DimensionReferenceSelection.Result([7], [0, 1]), selected, [], [], dropped);
        var miss = new Dictionary<long, string>();

        DimensionReferenceSelection.UpdateMissing(faces, selected.Faces, dropped, miss, static face => face.RawId);
        DimensionReferenceSelection.AnnotatePartialMisses(faces, decision, miss);

        Assert.Equal("face-near@50/t50 no neighbour own +-50/t50", miss[7]);
    }

    [Fact]
    public void WholeHostLostToNearGetsNeighbourDetail()
    {
        DimensionReferenceSelection.Face[] faces =
        [
            new("a", 7, new DimensionFacePick(50, 900, 0, 7), false),
            new("b", 8, new DimensionFacePick(50, 900, 20, 8), false),
        ];
        string?[] dropped = ["near", null];
        var selected = new DimensionReferenceSelection.Result([8], [1]);
        var decision = new DimensionReferenceSelection.Decision(new DimensionReferenceSelection.Result([7, 8], [0, 1]), selected, [], [], dropped);
        var miss = new Dictionary<long, string>();

        DimensionReferenceSelection.UpdateMissing(faces, selected.Faces, dropped, miss, static face => face.RawId);
        DimensionReferenceSelection.AnnotatePartialMisses(faces, decision, miss);

        Assert.Equal("near@0/t50 vs 8+20", miss[7]);
    }

    [Fact]
    public void WholeHostLostToEndsStaysBareAndWithoutDetailStripsIt()
    {
        DimensionReferenceSelection.Face[] faces =
        [
            new("a", 7, new DimensionFacePick(50, 900, 0, 7), false),
            new("b", 8, new DimensionFacePick(50, 900, 500, 8), false),
        ];
        string?[] dropped = ["ends", null];
        var selected = new DimensionReferenceSelection.Result([8], [1]);
        var decision = new DimensionReferenceSelection.Decision(new DimensionReferenceSelection.Result([7, 8], [0, 1]), selected, [], [], dropped);
        var miss = new Dictionary<long, string>();

        DimensionReferenceSelection.UpdateMissing(faces, selected.Faces, dropped, miss, static face => face.RawId);
        DimensionReferenceSelection.AnnotatePartialMisses(faces, decision, miss);

        Assert.Equal("ends", miss[7]);
        Assert.Equal("near", DimensionReferenceSelection.WithoutDetail("near@0/t50 no neighbour"));
    }

    [Fact]
    public void FaceSelectionKeepsEachLinesOwnFacesAndRetainsCrossingAndCornerMetadata()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Score = new DimLineScore(0, 0, 1000),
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
            [Candidate("start", 1, 0), Candidate("wall", 2, 1000, true, WitnessHost.Crossing),
             Candidate("near", 3, 1010), Candidate("end", 4, 2000)])];
        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];
        Assert.Contains(1, decision.Selected.Faces);
    }

    [Fact]
    public void InteriorLongitudinalWallFaceCanBeDiscardedByNearbyFace()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3, 4],
            [Candidate("start", 1, 0), Candidate("wall", 2, 1000, true, WitnessHost.Along),
             Candidate("near", 3, 1010, weight: BoundaryWeight.Insulation), Candidate("end", 4, 2000)])];
        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];
        Assert.DoesNotContain(1, decision.Selected.Faces);
        Assert.Contains(2, decision.Selected.Faces);
    }

    [Fact]
    public void ChainEdgeFaceDoesNotLoseToEqualNeighbourWithin30Mm()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3],
            [Candidate("start", 1, 0), Candidate("near", 2, 20), Candidate("end", 3, 2000)])];

        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];

        // The chain start must not shrink inward: equal faces tie and the first one stays.
        Assert.Contains(0, decision.Selected.Faces);
        Assert.DoesNotContain(1, decision.Selected.Faces);
    }

    [Fact]
    public void CornerAdoptedFaceWinsOverEqualNeighbourWithin30Mm()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []) { Adopted = new Dictionary<long, string> { [3] = "corner" } };
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3, 4],
            [Candidate("start", 1, 0), Candidate("plain", 2, 1000), Candidate("corner", 3, 1020), Candidate("end", 4, 2000)])];

        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];

        // Equal weight and distance: without the corner rank the tie would keep the first face.
        Assert.DoesNotContain(1, decision.Selected.Faces);
        Assert.Contains(2, decision.Selected.Faces);
    }

    [Fact]
    public void AbuttingCrossingWallFacesNeverBecomeZeroLengthSegment()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);
        DimensionReferenceSelection.Input[] inputs = [new(line, [1, 2, 3, 4],
            [Candidate("start", 1, 0), Candidate("a", 2, 1000, true, host: WitnessHost.Crossing),
             Candidate("b", 3, 1000, true, host: WitnessHost.Crossing, weight: BoundaryWeight.Brickwork), Candidate("end", 4, 2000)])];

        var decision = DimensionReferenceSelection.PrepareReferenceDecisions(inputs)[0];

        Assert.Equal(["start", "b", "end"], decision.Selected.Faces.Select(index => inputs[0].Faces[index].Key));
    }

    [Fact]
    public void GeometricDuplicatesIgnoreDifferentOwnersAndWeights()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            Weight = BoundaryWeight.RoomHole, Score = new DimLineScore(0, 0, 1000), TraceId = 1,
        };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(line, [1, 2], [Candidate("a", 1, 0, weight: BoundaryWeight.Brickwork), Candidate("b", 2, 500, weight: BoundaryWeight.Insulation)]),
            new(line with { TraceId = 2, Score = new DimLineScore(1, 0, 1000) }, [3, 4],
                [Candidate("c", 3, 0, weight: BoundaryWeight.Insulation), Candidate("d", 4, 500, weight: BoundaryWeight.Brickwork)]),
        ];
        var result = DimensionReferenceSelection.EvaluateLineCandidates(inputs);
        Assert.NotNull(result[0].Removal);
        Assert.Null(result[1].Removal);
    }

    [Theory]
    [InlineData(1200, true)]
    [InlineData(2000, false)]
    public void SelectLinesAndReferencesUsesWallAxesForTransferredHostDistance(double wallYMm, bool expectedRemoved)
    {
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var winner = loser with { TraceId = 10, Score = new DimLineScore(1, 0, 1000) };
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u", 3, 2000)]),
            new(winner, [1, 2], [Candidate("a", 1, 0), Candidate("b", 2, 1000)]),
        ];
        PlanWallAxes.Axis wall3 = new(
            new XYZ(0, UnitManager.MmToFoot(wallYMm), 0),
            XYZ.BasisX,
            UnitManager.MmToFoot(3000),
            0,
            3);
        ILookup<long, PlanWallAxes.Axis> wallAxes = new[] { wall3 }.ToLookup(static w => w.HostId);

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(
            inputs, roomCount: 2, filterEnabled: true, selectDuplicates: true, wallAxes);

        Assert.Equal(expectedRemoved, batch.Lines[0].Removal is not null);
        Assert.Equal(expectedRemoved, batch.Lines[1].Line.Adopted.ContainsKey(3));
    }

    [Theory]
    [InlineData(-800, 800, true, 2000, true)] // opposite sides, 500 mm apart along the line
    [InlineData(-800, 800, true, 1900, false)] // opposite sides, 400 mm apart along the line
    [InlineData(-800, 800, false, 1900, true)] // winner has no face on the opposite side
    [InlineData(800, 1200, true, 1900, true)] // same side
    public void SelectLinesAndReferencesAdoptsOppositeSideFaceOnlyWhenSegmentIsAtLeastMinimum(
        double winnerWallYMm, double loserWallYMm, bool winnerWallHasAlongFace, double loserFaceAlongMm, bool expectedRemoved)
    {
        var loser = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [])
        {
            TraceId = 20,
            Score = new DimLineScore(0, 0, 1000),
        };
        var winner = loser with
        {
            TraceId = 10,
            Score = new DimLineScore(1, 0, 1000),
            OwnBoundaryElementIds = [new ElementId(4)],
        };
        DimensionReferenceSelection.Face[] winnerFaces = winnerWallHasAlongFace
            ? [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("along", 4, 1500, host: WitnessHost.Along)]
            : [Candidate("a", 1, 0), Candidate("b", 2, 1000)];
        DimensionReferenceSelection.Input[] inputs =
        [
            new(loser, [1, 2, 3], [Candidate("a", 1, 0), Candidate("b", 2, 1000), Candidate("u", 3, loserFaceAlongMm)]),
            new(winner, [.. winnerFaces.Select(static f => f.RawId)], winnerFaces),
        ];
        PlanWallAxes.Axis[] axes =
        [
            new(new XYZ(0, UnitManager.MmToFoot(winnerWallYMm), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 4),
            new(new XYZ(0, UnitManager.MmToFoot(loserWallYMm), 0), XYZ.BasisX, UnitManager.MmToFoot(3000), 0, 3),
        ];

        var batch = DimensionReferenceSelection.SelectLinesAndReferences(
            inputs, roomCount: 2, filterEnabled: true, selectDuplicates: true, axes.ToLookup(static w => w.HostId));

        Assert.Equal(expectedRemoved, batch.Lines[0].Removal is not null);
        Assert.Equal(expectedRemoved, batch.Lines[1].Line.Adopted.ContainsKey(3));
    }

    private static DimensionReferenceSelection.Face Candidate(string key, long id, double along, bool crosses = false, WitnessHost host = WitnessHost.Other, BoundaryWeight weight = BoundaryWeight.Auxiliary)
    {
        var pick = new DimensionFacePick(100, 1000, along, id, Weight: weight);
        return new DimensionReferenceSelection.Face(key, id, pick, crosses) { Host = host };
    }

}
