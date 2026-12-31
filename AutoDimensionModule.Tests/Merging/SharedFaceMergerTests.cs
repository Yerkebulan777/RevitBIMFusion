using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Selection;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class SharedFaceMergerTests
{
    [Theory]
    [InlineData(16537.5, true)]
    [InlineData(16949, true)]
    [InlineData(16950, false)]
    [InlineData(17275, false)]
    public void MergeKeepsOverlappingParentOnItsSideOfOpposingLine(double x, bool rejected)
    {
        var parent = Line(1, -17275, -1) with { AlongMin = Mm(14755), AlongMax = Mm(22305) };
        var other = Line(2, 16650) with { AlongMin = Mm(16355), AlongMax = Mm(19325) };
        var axis = parent.Span with { PerpOffset = Mm(-x), AlongMin = Mm(12605) };

        Assert.Equal(rejected, SharedFaceMerger.ClosesOpposingGap(parent, axis, [other]));
        Assert.Equal(rejected, SharedFaceMerger.ClosesOpposingGap(parent, axis.Reversed, [other]));
        Assert.False(SharedFaceMerger.ClosesOpposingGap(parent with { AlongMax = Mm(15055) }, axis, [other]));
    }

    [Fact]
    public void MergesChainsEvenWhenBothAreLongerThanLegacyShortThreshold()
    {
        DimensionRunContext context = CreateContext([]);
        // Both chains are longer than 1000 mm: first is 1500 mm, second is 2000 mm.
        DimLine first = Chain(context, 11, 0, 0, 1500, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 1500, 3500, ["B", "C"]);

        RunLines result = MergeLines(context, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
        Assert.Empty(PlanCoverage.FindLostMeasures(Measures(context, [first, second]), Measures(context, result.Rooms)));
    }

    [Fact]
    public void MergesThroughAFaceRemovedAsDuplicate()
    {
        DimensionRunContext context = CreateContext([]);
        // An earlier selection removed "B" from the first chain as a duplicate of "C"; the faces still coincide geometrically, but no stable key is shared.
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]) with
        {
            ReferenceKeys = ["A"],
            RemovedReferenceKeys = ["B"],
            ReferenceAlongFt = [Mm(0)],
            ReferenceOwners = [new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork)],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0)],
        };
        DimLine second = Chain(context, 12, 100, 600, 2000, ["C", "D"]);

        RunLines result = MergeLines(context, [first, second]);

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

        RunLines result = MergeLines(context, [first, second]);

        Assert.Equal(merges ? 1 : 2, result.Rooms.Count);
        if (merges)
        {
            Assert.Equal(["A", "C", "D"], Assert.Single(result.Rooms).ReferenceKeys);
        }
    }

    [Fact]
    public void RejectsNewDuplicateButAllowsExistingDuplicate()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, Mm(1700), 0), XYZ.BasisX, Mm(3000), HalfWidth: 0, HostId: 12);
        DimensionRunContext context = CreateContext([wall]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 1000, 600, 2000, ["B", "C"]);
        // neighbour is 3300 mm from line 11 (out of range), 2300 mm from line 12 (out of range for shared-room-less line),
        // and 1300 mm from the joined line at y = 2000 (or 3300 - 2000 = 1300): joined adds a new duplicate segment with neighbour.
        DimLine neighbour = Chain(context, 13, 3300, 0, 600, ["A", "B"]) with
        {
            AlongMax = Mm(1100),
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        RunLines result = MergeLines(context, [first, second, neighbour]);

        Assert.Equal(3, result.Rooms.Count);
        Assert.Contains(result.Rooms, line => line.TraceId == neighbour.TraceId);
    }

    [Fact]
    public void AllowsMergeWhenDuplicateSegmentAlreadyExisted()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, Mm(1700), 0), XYZ.BasisX, Mm(3000), HalfWidth: 0, HostId: 12);
        DimensionRunContext context = CreateContext([wall]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 1000, 600, 2000, ["B", "C"]) with
        {
            Score = new DimLineScore(1, 1, 500),
        };
        // neighbour at y = 2600 shares room 100 and duplicates first's A-B before merge,
        // so merging first+second is allowed. The stronger partner is considered first.
        DimLine neighbour = Chain(context, 13, 2600, 0, 600, ["A", "B"]) with
        {
            AlongMax = Mm(1100),
            Score = new DimLineScore(-1, -1, 50),
        };

        List<DimLine> lines = [first, second, neighbour];
        var cache = new SharedFaceMerger.MergeCache(context);
        bool merged = SharedFaceMerger.TryMergeLine(cache, lines, 0);

        Assert.True(merged);
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, line => line.TraceId == neighbour.TraceId);
        Assert.Contains(lines, line => line.ReferenceKeys.SequenceEqual(["A", "B", "C"]));
    }

    [Fact]
    public void MergesWithHigherScorePartnerFirst()
    {
        DimensionRunContext context = CreateContext([]);
        // source has score -4; lowPartner is closer (100 mm) with lower score (-1),
        // highPartner is farther (750 mm) with higher score (+4).
        // DimStep.Dimensions tries partners with higher score first, so source merges with highPartner.
        DimLine source = Chain(context, 11, 0, 0, 600, ["A", "B"]) with
        {
            Score = new DimLineScore(-1, -1, 50, CollisionCount: 2),
        };
        DimLine lowPartner = Chain(context, 13, 100, 600, 2000, ["B", "C"]) with
        {
            Score = new DimLineScore(-1, -1, 50),
        };
        DimLine highPartner = Chain(context, 14, 750, -1400, 0, ["D", "A"]) with
        {
            Score = new DimLineScore(1, 1, 500) { MeanDensity = 1, Mass = 1, Crowding = 1 },
        };

        List<DimLine> lines = [source, lowPartner, highPartner];
        var cache = new SharedFaceMerger.MergeCache(context);
        bool merged = SharedFaceMerger.TryMergeLine(cache, lines, 0);

        Assert.True(merged);
        DimLine joined = Assert.Single(lines, line => line.ReferenceKeys.Count == 3);
        Assert.Equal(["D", "A", "B"], joined.ReferenceKeys);
        Assert.Contains(lines, line => line.TraceId == lowPartner.TraceId);
        Assert.Empty(PlanCoverage.FindLostMeasures(Measures(context, [source, lowPartner, highPartner]), Measures(context, lines)));
    }

    [Fact]
    public void AllowsMergeBelowParentsAverageAndWithScoreBetweenZeroAndOne()
    {
        DimensionRunContext context = CreateContext([]);
        // DimStep.Dimensions uses DimStep.CrossMerge thresholds (MergeLineMinScore = 0), no longer requiring > 1 or >= parents average.
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 600, 2000, ["B", "C"]) with
        {
            Score = new DimLineScore(12, 12, 500),
        };

        RunLines result = MergeLines(context, [first, second]);

        DimLine joined = Assert.Single(result.Rooms);
        Assert.Equal(["A", "B", "C"], joined.ReferenceKeys);
    }

    [Fact]
    public void RejectsMergeWhenLineScoreBelowMergeLineMinScore()
    {
        using var scope = new PairMinScoreScope(lineMin: 5);
        DimensionRunContext context = CreateContext([]);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 600, 2000, ["B", "C"]);

        RunLines result = MergeLines(context, [first, second]);

        Assert.Equal(2, result.Rooms.Count);
    }

    [Fact]
    public void RejectsMergeWhenOtherMergeParentWasSoleCleanCoverOfUniqueConnector()
    {
        DimensionRunContext context = CreateContext([]);
        // Line 1 has a 2000 mm Corner->Corner segment ("A".."C" at 0..2000).
        // Line 2 cleanly covers 0..2000, so if Line 2 were counted as a surviving neighbor, the segment would look non-unique;
        // excluding Line 2 keeps the protection active and rejects the merge that splits 0..2000 at 1000 mm.
        DimLine first = Chain(context, 11, 0, 0, 2000, ["A", "C"]) with
        {
            CornerFaceReferences = ["A", "C"],
        };
        DimLine second = Chain(context, 12, 100, 0, 2000, ["A2", "C2"]) with
        {
            CornerFaceReferences = ["A2", "C2"],
        };
        context.Faces.Add(new PlanLineDimensioner.PickedFace(new TestReference(new ElementId('M')), [new XYZ(Mm(1000), 0, 0)], 'M', WitnessHost.Crossing)
        {
            StableKey = "M",
            Weight = BoundaryWeight.Brickwork,
        });
        second = second with
        {
            ReferenceKeys = ["A2", "M", "C2"],
            ReferenceAlongFt = [Mm(0), Mm(1000), Mm(2000)],
            ReferenceOwners =
            [
                new FaceDuplicates.Owner('A', BoundaryWeight.Brickwork),
                new FaceDuplicates.Owner('M', BoundaryWeight.Brickwork),
                new FaceDuplicates.Owner('C', BoundaryWeight.Brickwork),
            ],
            ReferenceFaces = [new FaceKey('A', Mm(0), 0, 0), new FaceKey('M', Mm(1000), 0, 0), new FaceKey('C', Mm(2000), 0, 0)],
        };

        List<DimLine> lines = [first, second];
        var cache = new SharedFaceMerger.MergeCache(context);
        bool merged = SharedFaceMerger.TryMergeLine(cache, lines, 0);

        Assert.False(merged);
        Assert.Equal(2, lines.Count);
    }

    [Fact]
    public void RejectsMergeThatSplitsUniqueConnectorSegment()
    {
        DimensionRunContext context = CreateContext([]);
        // Parent 1 has a unique 2000 mm Corner->Corner segment ("A".."C" at 0..2000).
        // Parent 2 brings face "M" at 1000 mm inside that span, which would split the unique 2000 mm segment into 1000+1000.
        DimLine first = Chain(context, 11, 0, 0, 2000, ["A", "C"]) with
        {
            CornerFaceReferences = ["A", "C"],
        };
        DimLine second = Chain(context, 12, 100, 1000, 2000, ["M", "C"]) with
        {
            CornerFaceReferences = ["M", "C"],
        };

        List<DimLine> lines = [first, second];
        var cache = new SharedFaceMerger.MergeCache(context);
        bool merged = SharedFaceMerger.TryMergeLine(cache, lines, 0);

        Assert.False(merged);
        Assert.Equal(2, lines.Count);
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

        RunLines result = MergeLines(context, [first, second]);

        Assert.Equal(expectedCount, result.Rooms.Count);
    }

    // The same near-wall rule as DimStep.CrossMerge: two parents already inside the threshold may merge across the wall on the farther parent's axis.
    [Fact]
    public void CrossingWallBetweenTwoNearParentsMergesOnFarthestParentAxis()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 150, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, -400, 600, 2000, ["B", "C"]);

        RunLines result = MergeLines(context, [first, second]);

        // The parents stand 150 and 400 mm from the wall (inside the 500 mm threshold): only the farther parent's axis (-400) passes.
        Assert.Equal(-400, UnitManager.FootToWholeMm(Assert.Single(result.Rooms).CenterPoint.Y));
    }

    // Parents 100 and 150 mm from the wall between them: every parent axis is closer than the 300 mm floor, so DimStep.Dimensions shifts the axis
    // to 300 mm past the face on the farther parent's side, as DimStep.CrossMerge does.
    [Fact]
    public void CrossingWallBetweenNearParentsBelowFloorMergesAtFloor()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [wall]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 100, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, -150, 600, 2000, ["B", "C"]);

        RunLines result = MergeLines(context, [first, second]);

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

        RunLines result = MergeLines(context, [first, second]);

        Assert.Equal(300, Math.Abs(Position(Assert.Single(result.Rooms))));
    }

    [Fact]
    public void PairScoreCanOffsetOpposingLineGapAtFrontFloor()
    {
        using var scope = new PairMinScoreScope(lineMin: 1.0 / 9);
        var behind = new PlanWallAxes.Axis(new XYZ(0, Mm(-700), 0), XYZ.BasisX, Mm(5000), HalfWidth: 0, HostId: 12);
        DimLineContext scoring = Context(new DimensionReferenceCounter(), [behind]);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]);
        DimLine second = Chain(context, 12, 100, 600, 2000, ["B", "C"]);
        DimLine ahead = Chain(context, 13, -250, 0, 2000, ["D", "E"]) with { ShiftNormal = new XYZ(0, -1, 0) };

        RunLines result = MergeLines(context, [first, second, ahead]);

        Assert.Contains(ahead, result.Rooms);
        DimLine merged = Assert.Single(result.Rooms, line => line.TraceId != ahead.TraceId);
        Assert.Equal(-1, merged.Score!.Value.Gap);
        Assert.True(merged.Score.Value.Total < 1);
    }

    // The moved axis (y = -50) stands 280 mm from a wall at y = -330 that the 250 mm near-wall limit allows: the 300 mm test refuses it, as in DimStep.CrossMerge.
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

        RunLines result = MergeLines(context, [first, second, ahead]);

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

        RunLines result = MergeLines(context, [first, second]);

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

    [Fact]
    public void OpposingShiftInSharedFaceMergeStillMergesWithWorstCollisions()
    {
        using var scope = new PairMinScoreScope(lineMin: 0, pairMin: 0);
        DimLineJournal.Lines.Clear();
        DimLineContext scoring = Context(new DimensionReferenceCounter { CollisionCount = 5 });
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        var context = new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
        RoomRef smallRoom = new(new ElementId(100), 40);
        DimLine first = Chain(context, 11, 0, 0, 600, ["A", "B"]) with { Rooms = [smallRoom] };
        DimLine second = Chain(context, 12, 0, 600, 2000, ["B", "C"]) with { Rooms = [smallRoom], ShiftNormal = new XYZ(0, -1, 0) };

        RunLines result = MergeLines(context, [first, second]);

        Assert.Single(result.Rooms);
    }

    internal static RunLines MergeLines(DimensionRunContext context, List<DimLine> lines)
    {
        var cache = new SharedFaceMerger.MergeCache(context);
        int sourceIndex = 0;
        while (SharedFaceMerger.TryMergeLine(cache, lines, sourceIndex))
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
