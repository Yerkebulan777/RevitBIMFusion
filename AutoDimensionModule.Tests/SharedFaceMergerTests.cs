using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class SharedFaceMergerTests
{
    [Fact]
    public void MergesChainsEvenWhenBothAreLongerThanLegacyShortThreshold()
    {
        DimensionRunContext context = CreateContext([]);
        // Both chains are longer than 1000 mm: first is 1500 mm, second is 2000 mm.
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 1500, 3500, ["B", "C"]);

        RunLines result = MergeAtFace(context, 1500, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.Empty(PlanCoverage.FindLostMeasures(Measures(context, [first, second]), Measures(context, result.Rooms)));
    }

    [Fact]
    public void MergesThroughAFaceStageThirteenRemovedAsDuplicate()
    {
        DimensionRunContext context = CreateContext([]);
        // Stage 13 removed "B" from the first chain as a duplicate of "C"; the faces still coincide geometrically, but no stable key is shared.
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]) with
        {
            ReferenceKeys = ["A"],
            RemovedReferenceKeys = ["B"],
            ReferenceAlongFt = [Mm(0)],
            ReferenceOwners = [new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork)],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0)],
        };
        DimLine second = Chain(context, 12, 100, 600, 2000, ["C", "D"]);

        RunLines result = MergeAtFace(context, 600, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "C", "D"], joined.ReferenceKeys);
        Assert.Empty(PlanCoverage.FindLostMeasures(Measures(context, [first, second]), Measures(context, result.Rooms)));
    }

    [Theory]
    [InlineData(650, true)]
    [InlineData(700, false)]
    public void PairsRemovedFacesByGeometryWithinFaceGeometryMmOnly(double secondStart, bool merges)
    {
        DimensionRunContext context = CreateContext([]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]) with
        {
            ReferenceKeys = ["A"],
            RemovedReferenceKeys = ["B"],
            ReferenceAlongFt = [Mm(0)],
            ReferenceOwners = [new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork)],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0)],
        };
        DimLine second = Chain(context, 12, 100, secondStart, secondStart + 1400, ["C", "D"]);

        RunLines result = MergeAtFace(context, 600, [first, second]);

        Assert.Equal(merges ? 1 : 2, result.Rooms.Count);
        if (merges)
        {
            Assert.Equal(["A", "C", "D"], Assert.Single(result.Rooms).ReferenceKeys);
        }
    }

    [Theory]
    [InlineData(3300, false)]
    [InlineData(2600, true)]
    public void RejectsNewDuplicateButAllowsExistingDuplicate(double neighbourOffset, bool merges)
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, Mm(1700), 0), XYZ.BasisX, Mm(3000), HalfWidth: 0, HostId: 12);
        DimensionRunContext context = CreateContext([wall]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 1000, 600, 2000, ["B", "C"]);
        DimLine neighbour = Chain(context, 13, neighbourOffset, 0, 600, ["A", "B"]) with
        {
            AlongMax = Mm(1100),
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = MergeAtFace(context, 600, [first, second, neighbour]);

        Assert.Equal(merges ? 2 : 3, result.Rooms.Count);
        Assert.Contains(result.Rooms, line => line.TraceId == neighbour.TraceId);
        if (merges)
        {
            Assert.Contains(result.Rooms, line => line.ReferenceKeys.SequenceEqual(["A", "B", "C"]));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TriesNextSharedFacePairAfterRejectingTheNearestByItsAverage(bool rejectNearest)
    {
        DimensionRunContext context = CreateContext([]);
        DimLine source = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine unrelated = Chain(context, 12, 50, 0, 1500, ["X", "Y"]);
        DimLine near = Chain(context, 13, 100, 600, 2000, ["B", "C"]) with
        {
            Score = rejectNearest ? new DimLineScore(12, 12, 500) : new DimLineScore(-1, -1, 50),
        };
        DimLine far = Chain(context, 14, 750, -1400, 0, ["D", "A"]);

        RunLines result = MergeAtFace(context, 600, [source, unrelated, near, far]);

        if (rejectNearest)
        {
            DimLine joined = Assert.Single(result.Rooms, line => line.ReferenceKeys.Count == 3);
            Assert.Equal(["D", "A", "B"], joined.ReferenceKeys);
            Assert.Contains(result.Rooms, line => line.TraceId == near.TraceId);
        }
        else
        {
            DimLine joined = Assert.Single(result.Rooms, line => line.ReferenceKeys.Count == 4);
            Assert.Equal(["D", "A", "B", "C"], joined.ReferenceKeys);
        }

        Assert.Contains(result.Rooms, line => line.TraceId == unrelated.TraceId);
        Assert.Empty(PlanCoverage.FindLostMeasures(Measures(context, [source, unrelated, near, far]), Measures(context, result.Rooms)));
    }

    [Theory]
    [InlineData(2000, false, 2)]
    [InlineData(2250, true, 1)]
    [InlineData(2251, true, 2)]
    public void SharedPerpendicularWallScalesStageTwelveMergeLimitByOnePointFive(double offsetMm, bool sharePerpWall, int expectedCount)
    {
        var wall = new PlanWallAxes.Axis(new XYZ(Mm(1500), 0, 0), XYZ.BasisY, Mm(3000), HalfWidth: 0, HostId: 500);
        DimensionRunContext context = CreateContext([wall]);
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"]) with
        {
            Rooms = [new RoomRef(new ElementId(101), 100)],
            OwnBoundaryElementIds = sharePerpWall ? [new ElementId(11), new ElementId(500)] : [new ElementId(11)],
        };
        DimLine second = Chain(context, 12, offsetMm, 1500, 3500, ["B", "C"]) with
        {
            Rooms = [new RoomRef(new ElementId(102), 100)],
            OwnBoundaryElementIds = sharePerpWall ? [new ElementId(12), new ElementId(500)] : [new ElementId(12)],
        };

        RunLines result = MergeAtFace(context, 1500, [first, second]);

        Assert.Equal(expectedCount, result.Rooms.Count);
    }

    // The same near-wall rule as stage 11: two parents already inside the threshold may merge across the wall on the farther parent's axis.
    [Fact]
    public void CrossingWallBetweenTwoNearParentsMergesOnFarthestParentAxis()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 150, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, -400, 600, 2000, ["B", "C"]);

        RunLines result = MergeAtFace(context, 600, [first, second]);

        // The parents stand 150 and 400 mm from the wall (inside the 500 mm threshold): only the farther parent's axis (-400) passes.
        Assert.Equal(-400, UnitManager.FootToWholeMm(Assert.Single(result.Rooms).CenterPoint.Y));
    }

    // Parents 100 and 150 mm from the wall between them: every parent axis is closer than the 300 mm floor, so stage 12 shifts the axis
    // to 300 mm past the face on the farther parent's side, as stage 11 does.
    [Fact]
    public void CrossingWallBetweenNearParentsBelowFloorMergesAtFloor()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 100, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, -150, 600, 2000, ["B", "C"]);

        RunLines result = MergeAtFace(context, 600, [first, second]);

        Assert.Equal(-300, UnitManager.FootToWholeMm(Assert.Single(result.Rooms).CenterPoint.Y));
    }

    // The same pair with parents pointing at each other: the reversed direction must not turn the floor axis down.
    [Fact]
    public void OpposingNearParentsAcrossWallMergeAtFloor()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 100, 0, 600, ["A", "B"]);
        // Offsets run along each line's normal: this one points down, so offset 150 stands at y = -150.
        DimLine second = Chain(context, 12, 150, 600, 2000, ["B", "C"]) with { ShiftNormal = new XYZ(0, -1, 0) };

        RunLines result = MergeAtFace(context, 600, [first, second]);

        Assert.Equal(300, Math.Abs(Position(Assert.Single(result.Rooms))));
    }

    // The opposing line ahead leaves the front-floor candidate with Gap = -1, so it no longer meets the default line-score threshold.
    [Fact]
    public void OpposingLineAheadCanRejectTheFrontFloorCandidateByGap()
    {
        var behind = new PlanWallAxes.Axis(new XYZ(0, Mm(-700), 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [behind]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 600, 2000, ["B", "C"]);
        DimLine ahead = Chain(context, 13, -250, 0, 2000, ["D", "E"]) with { ShiftNormal = new XYZ(0, -1, 0) };

        RunLines result = MergeAtFace(context, 600, [first, second, ahead]);

        Assert.Equal([1, 2, 3], result.Rooms.Select(static line => line.TraceId));
    }

    // The moved axis (y = -50) stands 280 mm from a wall at y = -330 that the 250 mm near-wall limit allows: the 300 mm test refuses it, as on stage 11.
    [Fact]
    public void FrontShiftedAxisCloserThanFloorToAnotherWallIsRefused()
    {
        using var scope = new PairMinScoreScope(wallAhead: 250, wallBehind: 250);
        var wall = new PlanWallAxes.Axis(new XYZ(0, Mm(-330), 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 600, 2000, ["B", "C"]);
        DimLine ahead = Chain(context, 13, -250, 0, 2000, ["D", "E"]) with { ShiftNormal = new XYZ(0, -1, 0) };

        RunLines result = MergeAtFace(context, 600, [first, second, ahead]);

        Assert.DoesNotContain(result.Rooms, line => Position(line) == -50);
    }

    [Fact]
    public void MergesWhenFarAuxiliaryFaceIsDroppedAfterAxisShift()
    {
        var auxWall = new PlanWallAxes.Axis(new XYZ(0, Mm(-1500), 0), XYZ.BasisX, Mm(3000), HalfWidth: 0, HostId: 'X') { IsAuxiliary = true };
        DimensionRunContext context = CreateContext([auxWall]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('X')), [new XYZ(Mm(300), Mm(-1500), 0)], 'X', WitnessHost.Crossing)
        {
            StableKey = "X",
            Weight = BoundaryWeight.Auxiliary,
        });
        first = first with
        {
            OwnBoundaryElementIds = [new ElementId('A'), new ElementId('X'), new ElementId('B')],
            ReferenceKeys = ["A", "X", "B"],
            ReferenceAlongFt = [Mm(0), Mm(300), Mm(600)],
            ReferenceOwners =
            [
                new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork),
                new FaceDuplicates.Owner('X', BoundaryWeight.Auxiliary),
                new FaceDuplicates.Owner('B', BoundaryWeight.Brickwork),
            ],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0), new FaceKey('X', Mm(300), 0, 0), new FaceKey('B', Mm(600), 0, 0)],
        };
        DimLine second = Chain(context, 12, 200, 600, 2000, ["B", "C"]);

        RunLines result = MergeAtFace(context, 600, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.DoesNotContain(joined.BoundaryElementIds, static id => id.Value == 'X');
    }

    [Fact]
    public void FinalCollinearMergePreservesFrozenSupportsIncludingAuxiliary()
    {
        var auxWall = new PlanWallAxes.Axis(new XYZ(0, Mm(-1500), 0), XYZ.BasisX, Mm(3000), HalfWidth: 0, HostId: 'X') { IsAuxiliary = true };
        DimensionRunContext context = CreateContext([auxWall]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('X')), [new XYZ(Mm(300), Mm(-1500), 0)], 'X', WitnessHost.Crossing)
        {
            StableKey = "X",
            Weight = BoundaryWeight.Auxiliary,
        });
        first = first with
        {
            OwnBoundaryElementIds = [new ElementId('A'), new ElementId('X'), new ElementId('B')],
            ReferenceKeys = ["A", "X", "B"],
            ReferenceAlongFt = [Mm(0), Mm(300), Mm(600)],
            ReferenceOwners =
            [
                new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork),
                new FaceDuplicates.Owner('X', BoundaryWeight.Auxiliary),
                new FaceDuplicates.Owner('B', BoundaryWeight.Brickwork),
            ],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0), new FaceKey('X', Mm(300), 0, 0), new FaceKey('B', Mm(600), 0, 0)],
        };
        DimLine second = Chain(context, 12, 200, 600, 2600, ["B", "C"]);

        RunLines result = FinalCollinearMerge.Run(context, RunLines.FromLines([first, second]), []);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "X", "B", "C"], joined.ReferenceKeys);
    }

    internal static RunLines MergeAtFace(DimensionRunContext context, double alongMm, List<DimLine> lines)
    {
        var faceCenter = new XYZ(Mm(alongMm), 0, 0);
        var cache = new SharedFaceMerger.MergeCache(context);
        int sourceIndex = 0;
        while (SharedFaceMerger.TryMergeLineAtFace(cache, lines, sourceIndex, faceCenter, DimLineStyles.References))
        {
            sourceIndex = lines.Count - 1;
        }

        return RunLines.FromLines(lines);
    }

    internal static DimensionRunContext CreateContext(IReadOnlyList<PlanWallAxes.Axis> own)
    {
        DimLineContext scoring = Context(new DimensionReferenceCounter(), own: own);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        return new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
    }

    internal static DimLine Chain(DimensionRunContext context, int wall, double offset, double start, double end, string[] keys)
    {
        double[] along = [start, end];
        for (int i = 0; i < keys.Length; i++)
        {
            int host = keys[i][0];
            context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId(host)), [new XYZ(Mm(along[i]), 0, 0)], host, WitnessHost.Crossing)
            {
                StableKey = keys[i],
                Weight = BoundaryWeight.Brickwork,
            });
        }

        return Line(wall, offset) with
        {
            TraceId = context.Scoring.TraceIds.Allocate(),
            AlongMin = Mm(start),
            AlongMax = Mm(end),
            ReferenceKeys = keys,
            ReferenceAlongFt = [.. along.Select(Mm)],
            ReferenceOwners = [.. keys.Select(static key => new FaceDuplicates.Owner(key[0], BoundaryWeight.Brickwork))],
            ReferenceFaces = [.. keys.Select((key, index) => new FaceKey(key[0], Mm(along[index]), 0, 0))],
            Score = new DimLineScore(-1, -1, 50),
        };
    }

    private static HashSet<PlanMeasure> Measures(DimensionRunContext context, IEnumerable<DimLine> lines)
        => PlanCoverage.CollectMeasuredPairs(lines.Select(line => DimensionChainRequests.CreateRetainedChainFact(context, line, context.ReferencesOf(line))!));
}
