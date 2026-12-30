using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Selection;
using AutoDimensionModule.TextLayout;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;
using static AutoDimensionModule.Tests.MergeAxisScoreTests;

namespace AutoDimensionModule.Tests;

// Порог склейки DimStep.CrossMerge и DimStep.Dimensions: предел своих стен (OwnWallMaxMm).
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

    // ---------- Фикстуры ----------

    // A wall across the dimension line: centre x, from yFrom upward 1000 mm, thickness 100.
    private static PlanWallAxes.Axis CrossWall(int xMm, int yFromMm, long hostId, int halfMm = 50, int lengthMm = 1000)
        => new(new XYZ(Mm(xMm), Mm(yFromMm), 0), XYZ.BasisY, Mm(lengthMm), Mm(halfMm), hostId);

    private static DimensionRunContext CreateRunContext(IReadOnlyList<PlanWallAxes.Axis> own)
    {
        DimLineContext scoring = Context(new DimensionReferenceCounter(), own: own);
        var type = new DimensionType(new ElementId(1), 0.003, 1);
        return new DimensionRunContext(new DimensionTextLayoutSession(), new PlanViewRun(0, type, type, 1e-6), scoring, new FaceTable());
    }

    private static DimLine Chain(DimensionRunContext context, int wall, double offset, double start, double end, params string[] keys)
        => SharedFaceMergerTests.Chain(context, wall, offset, start, end, keys);

    private static RunLines MergeChains(DimensionRunContext context, params DimLine[] lines)
        => SharedFaceMergerTests.MergeLines(context, [.. lines]);
}
