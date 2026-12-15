using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

// Пороги склейки этапов 11 и 12: предел своих стен (OwnWallMaxMm) и предел пролёта между элементами двух линий (DuplicateShortSegmentMaxMm).
// Линии идут вдоль X и стоят у y = 0 и y = ±100. Поперечная стена (CrossWall) стоит поперёк них: центр x, от yFrom вверх.
[Collection("DimLineJournal")]
public sealed class MergeThresholdRuleTests
{
    // ---------- Правило 1: предел своих стен ----------

    [Theory]
    [InlineData(-2000, 2)] // Every trial axis stands 2000 mm and farther from the own parallel wall.
    [InlineData(-1400, 1)] // The middle axis stands 1450 mm from it.
    public void StageTwelveOwnWallLimitKeepsChainsApartBeyondLimit(int wallMm, int expected)
    {
        DimensionRunContext context = CreateRunContext([Wall(wallMm, 11)]);

        RunLines result = MergeChains(context, Chain(context, 11, 0, 0, 2000, "A", "B"), Chain(context, 12, 100, 2000, 3000, "B", "C"));

        Assert.Equal(expected, result.Rooms.Count);
    }

    [Theory]
    [InlineData(-2000, 2)]
    [InlineData(-1400, 1)]
    public void StageElevenOwnWallLimitCountsWallAdoptedFromAnotherLine(int wallMm, int expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        // Line 2 took wall 7 over from another line: its Id is adopted, not its own from the start.
        DimLine second = Line(2, 100, length: 2000) with
        {
            Adopted = new Dictionary<long, string> { [7] = "corner" },
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [2] = new(BoundaryWeight.Brickwork, "вес"),
                [7] = new(BoundaryWeight.Brickwork, "вес"),
            },
        };

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 2000), second],
            Context(new DimensionReferenceCounter(), own: [Wall(wallMm, 7)]));

        Assert.Equal(expected, result.Count);
    }

    [Fact]
    public void StageTwelveOwnWallLimitCountsWallAdoptedFromAnotherLine()
    {
        DimensionRunContext context = CreateRunContext([Wall(-2000, 7)]);
        DimLine second = Chain(context, 12, 100, 2000, 3000, "B", "C") with
        {
            Adopted = new Dictionary<long, string> { [7] = "corner" },
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [12] = new(BoundaryWeight.Brickwork, "вес"),
                [7] = new(BoundaryWeight.Brickwork, "вес"),
            },
        };

        RunLines result = MergeChains(context, Chain(context, 11, 0, 0, 2000, "A", "B"), second);

        Assert.Equal(2, result.Rooms.Count);
    }

    // The perpendicular own wall of line 2 runs below both lines (they stand at y = 0 and y = -100): the distance is measured to its near end.
    [Theory]
    [InlineData(-2700, 2)] // Near end 1600 mm from the nearest axis (that of line 2).
    [InlineData(-2600, 1)] // Exactly the limit from the axis of line 2: the pair merges on it.
    public void StageElevenOwnWallLimitMeasuresPerpendicularWallToItsNearEnd(int fromYMm, int expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 5000);
        DimLine second = Line(2, 100, -1) with { AlongMin = Mm(1000), AlongMax = Mm(2000) };

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([Line(1, 0, length: 2000), second],
            Context(new DimensionReferenceCounter(), own: [CrossWall(1500, fromYMm, 2)]));

        Assert.Equal(expected, result.Count);
    }

    // The front floor moves every trial axis back to -50; that moved axis is checked against the own wall like any other.
    [Theory]
    [InlineData(1490, 3)] // The moved axis stands 1540 mm from the own wall: the pair stays apart.
    [InlineData(1390, 2)] // 1440 mm: the pair merges at -50.
    public void StageElevenOwnWallLimitChecksFrontFloorMovedAxis(int ownWallMm, int expected)
    {
        using var scope = new PairMinScoreScope(lineMin: -100, pairMin: -100, maxPerp: 120, wallAhead: 250, wallBehind: 250);
        // The line ahead belongs to another room, so the pair limit stays 120 mm and it never pairs with a parent.
        DimLine ahead = Line(9, -250, -1, 2000) with { Rooms = [new RoomRef(new ElementId(200), 100)] };
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0), Line(2, 100), ahead],
            Context(new DimensionReferenceCounter(), [Wall(-700, 100)], [Wall(ownWallMm, 1)]));

        Assert.Equal(expected, result.Count);
        Assert.Equal(expected == 2, result.Any(static line => line.OwnBoundaryElementIds.Count == 2));
    }

    [Theory]
    [InlineData(-1, false)] // 300 mm behind the wall at 0: 2000 mm from the own wall at 1700.
    [InlineData(1, true)]   // 300 mm ahead of it: 1400 mm from the own wall.
    public void OwnWallLimitChecksWallShiftFallbackAxis(int shiftSide, bool allowed)
    {
        using var scope = new PairMinScoreScope();
        PlanWallAxes.Axis[] walls = [Wall(0, 100)];
        // The own wall at 1700 keeps every axis from 200 up.
        var own = new[] { Wall(1700, 1) }.ToLookup(static wall => wall.HostId);
        MergeFrame pair = MergeFrame.Create(Line(1, 160), Line(2, 260));

        var result = RoomMergePair.TryShiftAwayFromWall(pair, new(walls[0], Mm(160), 300), walls, own, shiftSide);

        Assert.Equal(allowed, result.Axis is not null);
        Assert.True(allowed || result.Why!.StartsWith("wall-axis", StringComparison.Ordinal), result.Why);
    }

    // ---------- Правило 2: предел пролёта, этап 11 ----------

    // Cross walls of the two lines 200 mm apart along the line (x 950..1050 and 1250..1350), on opposite sides of the axes; the normals oppose.
    [Fact]
    public void StageElevenSpanLimitKeepsOppositeSideWallsOfOpposingLinesApart()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLineJournal.Lines.Clear();
        var references = new DimensionReferenceCounter
        {
            Faces = line => line.OwnBoundaryElementIds.Count == 2
                ? [Face(1050, 1), Face(1250, 2)]
                : [],
        };

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, -1, length: 2000)],
            Context(references, own: [CrossWall(1000, 100, 1), CrossWall(1300, -1200, 2)]));

        Assert.Equal(2, result.Count);
        Assert.Contains(DimLineJournal.Lines, static row => row.Contains("#1+#2 stay side-segment 1/2 200<500", StringComparison.Ordinal));
    }

    [Fact]
    public void StageElevenSpanLimitChecksSameDirectionNormals()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, length: 2000)],
            Context(new DimensionReferenceCounter(), own: [CrossWall(1000, 100, 1), CrossWall(1300, -1200, 2)]));

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void StageElevenSpanLimitChecksSameSideWalls()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, -1, length: 2000)],
            Context(new DimensionReferenceCounter(), own: [CrossWall(1000, 100, 1), CrossWall(1300, 200, 2)]));

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void StageElevenSpanLimitCountsWallCrossingTheAxis()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, -1, length: 2000)],
            Context(new DimensionReferenceCounter(), own: [CrossWall(1000, -500, 1, lengthMm: 1600), CrossWall(1300, -1200, 2)]));

        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void StageElevenSpanLimitNeedsNoMeasuredFaces()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, -1, length: 2000)],
            Context(new DimensionReferenceCounter(), own: [CrossWall(1000, 100, 1), CrossWall(1300, -1200, 2)]));

        Assert.Equal(2, result.Count);
    }

    // The end of a parallel own wall standing on the axis (x 1000..1300) is a reference too: 200 mm to the other line's cross wall.
    [Fact]
    public void StageElevenSpanLimitCountsParallelWallEnd()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        PlanWallAxes.Axis along = new(new XYZ(Mm(1000), 0, 0), XYZ.BasisX, Mm(300), Mm(50), 1);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, -1, length: 2000)],
            Context(new DimensionReferenceCounter(), own: [along, CrossWall(1550, -1200, 2)]));

        Assert.Equal(2, result.Count);
    }

    // A column the line dimensions (Outline strip witness) has no wall axis: only its plan outline tells where it stands.
    [Fact]
    public void StageElevenSpanLimitReadsColumnWitnessFromItsOutline()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = Line(1, 0, length: 2000) with { DimensionElementIds = [71] };
        DimLineContext context = OutlineContext([], Frame(71, 1000, -100, 50, 50), Frame(2, 1300, -650, 50, 550));

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, Line(2, 100, -1, length: 2000)], context);

        Assert.Equal(2, result.Count);
    }

    [Theory]
    [InlineData(700, 2)]  // 200 mm between the walls.
    [InlineData(1600, 1)] // Exactly 500 mm holds.
    [InlineData(1601, 1)]
    public void StageElevenSpanLimitHoldsAtTheLimit(int secondXMm, int expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms(
            [Line(1, 0, length: 2000), Line(2, 100, -1, length: 2000)],
            Context(new DimensionReferenceCounter(), own: [CrossWall(1000, 100, 1), CrossWall(secondXMm, -1200, 2)]));

        Assert.Equal(expected, result.Count);
    }

    // A wall both lines own separates the two (x 1050..1150): neither of them is its neighbour in the chain.
    [Fact]
    public void StageElevenSpanLimitSharedWallBetweenBreaksTheAdjacency()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = Line(1, 0, length: 2000) with
        {
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(5)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.Brickwork, "вес"),
                [5] = new(BoundaryWeight.Brickwork, "вес"),
            },
        };
        DimLine second = Line(2, 100, -1, length: 2000) with
        {
            OwnBoundaryElementIds = [new ElementId(2), new ElementId(5)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [2] = new(BoundaryWeight.Brickwork, "вес"),
                [5] = new(BoundaryWeight.Brickwork, "вес"),
            },
        };

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second], Context(new DimensionReferenceCounter(),
            own: [CrossWall(1000, 100, 1), CrossWall(1100, -1200, 5), CrossWall(1200, -1200, 2)]));

        Assert.Single(result);
    }

    // ---------- Правило 2: предел пролёта, этап 12 ----------

    [Fact]
    public void StageTwelveSpanLimitKeepsChainsApart()
    {
        DimLineJournal.Lines.Clear();
        DimensionRunContext context = CreateRunContext([CrossWall(1000, 100, 21), CrossWall(1300, -1200, 22)]);

        RunLines result = MergeChains(context,
            Own(Chain(context, 11, 0, 0, 2000, "A", "B"), 21),
            Own(Chain(context, 12, 100, 2000, 3000, "B", "C"), 22));

        Assert.Equal(2, result.Rooms.Count);
        Assert.Contains(DimLineJournal.Lines, static row => row.Contains("#1+#2 merge skipped: side-segment 21/22 200<500", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1600, 1)] // Exactly 500 mm holds.
    [InlineData(1601, 1)]
    public void StageTwelveSpanLimitHoldsAtTheLimit(int secondXMm, int expected)
    {
        DimensionRunContext context = CreateRunContext([CrossWall(1000, 100, 21), CrossWall(secondXMm, -1200, 22)]);

        RunLines result = MergeChains(context,
            Own(Chain(context, 11, 0, 0, 2000, "A", "B"), 21),
            Own(Chain(context, 12, 100, 2000, 3000, "B", "C"), 22));

        Assert.Equal(expected, result.Rooms.Count);
    }

    [Fact]
    public void StageTwelveSpanLimitReadsColumnWitnessFromItsOutline()
    {
        // The column (x 950..1050) is a witness of the first chain; the cross wall of the second chain is known only by its outline.
        DimensionRunContext context = CreateRunContext([]) with
        {
            Scoring = OutlineContext([], Frame(71, 1000, -100, 50, 50), Frame(22, 1300, -650, 50, 550)),
        };
        DimLine first = Chain(context, 11, 0, 0, 2000, "A", "B") with { DimensionElementIds = [71] };
        DimLine second = Chain(context, 12, 100, 2000, 3000, "B", "C") with { DimensionElementIds = [22] };

        RunLines result = MergeChains(context, first, second);

        Assert.Equal(2, result.Rooms.Count);
    }

    // ---------- Фикстуры ----------

    // A wall across the dimension line: centre x, from yFrom upward 1000 mm, thickness 100.
    private static PlanWallAxes.Axis CrossWall(int xMm, int yFromMm, long hostId, int halfMm = 50, int lengthMm = 1000)
        => new(new XYZ(Mm(xMm), Mm(yFromMm), 0), XYZ.BasisY, Mm(lengthMm), Mm(halfMm), hostId);

    // Axis-aligned plan outline of an element: centre and half extents in mm.
    private static (long HostId, LabelQuad Frame) Frame(long hostId, int xMm, int yMm, int halfXMm, int halfYMm)
        => (hostId, new LabelQuad(new LabelPoint(Mm(xMm), Mm(yMm)), new LabelPoint(1, 0), Mm(halfXMm), Mm(halfYMm)));

    private static DimLineMeasurement.Face Face(int xMm, long hostId)
        => new([new XYZ(Mm(xMm), 0, 0)], hostId, WitnessHost.Crossing);

    // A scoring context without wall axes whose obstacle set carries the given element outlines.
    private static DimLineContext OutlineContext(IReadOnlyList<PlanWallAxes.Axis> own, params (long HostId, LabelQuad Frame)[] frames)
        => new(new View(), new DimensionReferenceCounter(), own, [], new TraceIds())
        {
            GapObstacles = new OutlineObstacleSet([], _ => frames),
        };

    private static DimensionRunContext CreateRunContext(IReadOnlyList<PlanWallAxes.Axis> own)
    {
        DimLineContext scoring = Context(new DimensionReferenceCounter(), own: own);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        return new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
    }

    private static DimLine Chain(DimensionRunContext context, int wall, double offset, double start, double end, params string[] keys)
        => SharedFaceMergerTests.Chain(context, wall, offset, start, end, keys);

    // The chain also owns the wall with the given raw Id.
    private static DimLine Own(DimLine line, long rawId)
        => line with
        {
            OwnBoundaryElementIds = [.. line.OwnBoundaryElementIds, new ElementId(rawId)],
            ElementWeights = new Dictionary<long, BoundaryWeightVote>(line.ElementWeights) { [rawId] = new(BoundaryWeight.Brickwork, "вес") },
        };

    private static RunLines MergeChains(DimensionRunContext context, params DimLine[] lines)
        => SharedFaceMergerTests.MergeLines(context, [.. lines]);
}
