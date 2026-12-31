using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

[Xunit.Collection("DimLineJournal")]
public sealed class MergeInsideRoomTests
{
    private const long Room = 10;

    [Fact]
    public void FarOwnWallDoesNotBlockInsideRoomMerge()
    {
        PlanWallAxes.Axis wall = new(new XYZ(0, Mm(2600), 0), new XYZ(1, 0, 0), 10, 0, 1);
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 1000, along1: 2000)],
            new DimLineContext(new View(), new DimensionReferenceCounter(), [wall], [], new TraceIds()),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.ContourCollinearPerpMm);

        Assert.Single(merged);
    }

    [Fact]
    public void AbsorbedLinesKeepTheirShiftReasonInTheJournal()
    {
        var traceIds = new TraceIds();
        DimLine first = Segment(traceIds.Allocate(), along0: 0, along1: 1000) with { OffsetWhy = "(base250+gap50)" };
        DimLine second = Segment(traceIds.Allocate(), along0: 1000, along1: 2000) with { OffsetWhy = "(base250)" };
        DimLineJournal.Lines.Clear();

        Assert.Single(RoomBoundaryFilter.MergeShiftedLines(
            [first, second],
            new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], traceIds)));

        Assert.Contains(DimLineJournal.Lines, static text => text.EndsWith("merged #1 (base250+gap50)", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static text => text.EndsWith("merged #2 (base250)", StringComparison.Ordinal));
    }

    [Fact]
    public void MergeTakesNextTraceIdAndRecordsParents()
    {
        var traceIds = new TraceIds();
        int first = traceIds.Allocate();
        int second = traceIds.Allocate();

        DimLine line = Assert.Single(RoomLineMerger.MergeInsideRoom(
            [Segment(first, along0: 0, along1: 1000), Segment(second, along0: 1700, along1: 2700)],
            new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], traceIds),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.ContourCollinearPerpMm));

        Assert.Equal(3, line.TraceId);
        Assert.True(traceIds.TryGetParents(line.TraceId, out int[] parents));
        Assert.Equal([first, second], parents);
        Assert.False(traceIds.TryGetParents(first, out _));
    }

    [Fact]
    public void ChainedMergeKeepsIntermediateParents()
    {
        var traceIds = new TraceIds();
        int first = traceIds.Allocate();
        int second = traceIds.Allocate();
        int third = traceIds.Allocate();

        DimLine line = Assert.Single(RoomLineMerger.MergeInsideRoom(
            [Segment(first, along0: 0, along1: 1000), Segment(second, along0: 1700, along1: 2700), Segment(third, along0: 3400, along1: 4400)],
            new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], traceIds),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.ContourCollinearPerpMm));

        Assert.True(traceIds.TryGetParents(line.TraceId, out int[] parents));
        int intermediate = Assert.Single(parents, static id => id > 3);
        Assert.Equal([intermediate, third], parents);
        Assert.True(traceIds.TryGetParents(intermediate, out int[] sources));
        Assert.Equal([first, second], sources);
    }

    [Fact]
    public void CollinearGap700MmMergesWhenAlongIsCollinearGap()
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 1700, along1: 2700)],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.ContourCollinearPerpMm);

        DimLine line = Assert.Single(merged);
        Assert.Equal(0, UnitManager.FootToWholeMm(line.AlongMin));
        Assert.Equal(2700, UnitManager.FootToWholeMm(line.AlongMax));
    }

    [Fact]
    public void CollinearGapAboveCollinearGapDoesNotMerge()
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 2501, along1: 3501)],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.ContourCollinearPerpMm);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void RoomMergeThresholdsDoNotMergeGap700Mm()
    {
        double roomMergeMm = DimensionThresholds.ContourCollinearPerpMm;
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 1700, along1: 2700)],
            NoWalls(),
            roomMergeMm,
            roomMergeMm);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void SmallRoomPerp2000MmMergesWithSmallRoomThreshold()
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000, yMm: 0), Segment(2, along0: 0, along1: 1000, yMm: 2000)],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm);

        Assert.Single(merged);
    }

    [Fact]
    public void SmallRoomPerp2000MmDoesNotMergeWithRoomMergePerp()
    {
        double roomMergeMm = DimensionThresholds.ContourCollinearPerpMm;
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000, yMm: 0), Segment(2, along0: 0, along1: 1000, yMm: 2000)],
            NoWalls(),
            roomMergeMm,
            roomMergeMm);

        Assert.Equal(2, merged.Count);
    }

    [Theory]
    [InlineData(3000, 1, true)]
    [InlineData(3001, 1, false)]
    [InlineData(3000, -1, true)]
    [InlineData(3001, -1, false)]
    public void SmallRoomPerpLimitIsTheSameForOpposingAndSameShift(double yMm, int sign, bool merges)
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, 0, 1000, 0) with { Score = Segment(1, 0, 1000, 0).Score!.Value with { Mass = 0.1 } }, Segment(2, 0, 1000, yMm, normalY: -sign)],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true);

        Assert.Equal(merges, merged.Count == 1);
    }

    [Fact]
    public void FarOwnWallBlocksSmallRoomEndMerge()
    {
        PlanWallAxes.Axis ownWall = new(new XYZ(0, Mm(2600), 0), new XYZ(1, 0, 0), 10, 0, 1);
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1), Segment(2, along0: 0, along1: 1000, yMm: -1000, normalY: -1)],
            new DimLineContext(new View(), new DimensionReferenceCounter(), [ownWall], [], new TraceIds()),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true);

        Assert.Equal(2, merged.Count);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void OpposingEndMergeKeepsWinnerAxis(int firstTrace, int secondTrace)
    {
        DimLine first = Segment(firstTrace, along0: 0, along1: 1000, yMm: 0, normalY: 1);
        DimLine second = Segment(secondTrace, along0: 0, along1: 1000, yMm: -1000, normalY: -1);
        first = first with { BuildingCenter = new XYZ(0, Mm(2000), 0) };
        second = second with { BuildingCenter = first.BuildingCenter };

        DimLine merged = Assert.Single(RoomLineMerger.MergeInsideRoom(
            [first, second],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true));

        double winnerPosition = first.ShiftNormal.Y * first.PerpOffset;
        double mergedPosition = merged.ShiftNormal.Y * merged.PerpOffset;
        Assert.Equal(first.ShiftNormal.Y, merged.ShiftNormal.Y, 6);
        Assert.Equal(winnerPosition, mergedPosition, 6);
    }

    [Fact]
    public void OpposingNeighbourJoinsMergedLineByScore()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 0, normalY: 1);
        DimLine opposing = Segment(3, along0: 0, along1: 2000, yMm: -1000, normalY: -1);

        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [first, second, opposing],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true);

        Assert.Single(merged);
    }

    [Fact]
    public void CollinearWithinFiftyMmMergesDespiteNearWall()
    {
        using var pairMin = new PairMinScoreScope();
        // The near wall is the line's own (host 1 + 1000 in GapWallsOnly): a foreign wall at 90 mm crowds the text and blocks the merge.
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)], OwnBoundaryElementIds = [new ElementId(1), new ElementId(1001)] };
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 3, normalY: 1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        PlanWallAxes.Axis nearWall = new(new XYZ(0, Mm(90), 0), new XYZ(1, 0, 0), 77, 0, 1);

        var context = new DimLineContext(new View(), new DimensionReferenceCounter
        {
            PackingResult = line => MergeAxisScoreTests.F(line, Math.Abs(line.PerpOffset - first.PerpOffset) < 1e-8 ? 1 : -1),
        }, [], [nearWall with { HostId = nearWall.HostId + 1000 }], new TraceIds());
        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([first, second], context);

        Assert.Single(merged);
    }

    [Fact]
    public void NearWallPairPreservesAnAllowedExistingGap()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);

        var context = new DimLineContext(new View(), new DimensionReferenceCounter
        {
            PackingResult = line => MergeAxisScoreTests.F(line, Math.Abs(line.PerpOffset - first.PerpOffset) < 1e-8 ? 1 : -1),
        }, [], [nearWall with { HostId = nearWall.HostId + 1000 }], new TraceIds());
        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([first, second], context);

        DimLine line = Assert.Single(merged);
        Assert.Equal(210d, UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y));
    }

    [Fact]
    public void InsideRoomMergeShiftsAxisToFloorLikeLongMerge()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.MergeInsideRoom([first, second], GapWallsOnly(nearWall), 1000, 500);

        DimLine line = Assert.Single(merged);
        Assert.Equal(260d, UnitManager.FootToWholeMm(line.PerpOffset));
    }

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(1500, -1)]
    public void OpposedInsideRoomMergeUsesFreeSpaceUnlessTheAxisIsLongEnough(int lengthMm, int expectedNormalY)
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1) with { BuildingCenter = new XYZ(0, Mm(-500), 0) };
        DimLine second = Segment(2, along0: 1000, along1: 1000 + lengthMm, yMm: -260, normalY: -1) with { BuildingCenter = first.BuildingCenter };
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.MergeInsideRoom([first, second], GapWallsOnly(nearWall), 1000, 500, smallRoom: true);

        DimLine line = Assert.Single(merged);
        Assert.Equal(expectedNormalY, line.ShiftNormal.Y);
        Assert.Equal(260d, UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y));
    }

    [Fact]
    public void SmallRoomMergeScoresMergedLineWithItsWallGap()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1) with { BuildingCenter = new XYZ(0, Mm(-500), 0) };
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: -260, normalY: -1) with { BuildingCenter = first.BuildingCenter };
        PlanWallAxes.Axis farWall = new(new XYZ(0, Mm(-3000), 0), new XYZ(1, 0, 0), 77, 0, 5);
        DimLineContext context = GapWallsOnly(farWall);

        DimLine merged = Assert.Single(RoomLineMerger.MergeInsideRoom([first, second], context, 1000, 500, smallRoom: true));

        Assert.True(merged.ScoreGapMm > 0);
        Assert.Equal(context.PrepareAndScoreLine(merged).Score!.Value.Gap, merged.Score!.Value.Gap, 9);
    }

    [Theory]
    [InlineData(500, 1)]
    [InlineData(1000, 1)]
    [InlineData(1500, 1)]
    public void InsideRoomMergeAllowsWallBetween(int wallLengthMm, int expectedCount)
    {
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250, normalY: 1);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250, normalY: 1);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(wallLengthMm), 0, 1);

        List<DimLine> merged = RoomLineMerger.MergeInsideRoom([first, second], GapWallsOnly(wall), 1000, 500);

        Assert.Equal(expectedCount, merged.Count);
    }

    [Fact]
    public void PairWithLineInBandMergesOnItsAxis()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: -400, normalY: -1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis capWall = new(new XYZ(0, Mm(1000), 0), new XYZ(1, 0, 0), Mm(3000), 0, 2);

        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [nearWall with { HostId = nearWall.HostId + 1000 }, capWall with { HostId = 1002 }], new TraceIds());
        DimLineJournal.Lines.Clear();
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        Assert.True(UnitManager.FootToWholeMm(merged.PerpOffset * merged.ShiftNormal.Y) is 280 or 400);
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains(" shift "));
    }

    [Fact]
    public void BandLineNotFacingWallDoesNotBlockShift()
    {
        using var scope = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 400, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 160, normalY: 1);
        PlanWallAxes.Axis wall = new(new XYZ(Mm(1000), 0, 0), new XYZ(1, 0, 0), Mm(1000), 0, 1);

        AxisSpan? shifted = RoomMergePair.TryShiftAwayFromWall(
            MergeFrame.Create(first, second), new PlanWallAxes.ParallelWallBlock(wall, Mm(160), 300), [wall], NoOwn()).Axis;

        Assert.True(shifted.HasValue);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Value.PerpOffset));
    }

    [Fact]
    public void BandLineFacingWallAllowsShift()
    {
        using var scope = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 400, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 160, normalY: 1);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(2000), 0, 1);

        AxisSpan? shifted = RoomMergePair.TryShiftAwayFromWall(
            MergeFrame.Create(first, second), new PlanWallAxes.ParallelWallBlock(wall, Mm(160), 300), [wall], NoOwn(), shiftSide: 1).Axis;

        Assert.True(shifted.HasValue);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Value.PerpOffset));
    }

    [Fact]
    public void OpposingShiftSideUsesMinimumGapNotMean()
    {
        using var scope = new PairMinScoreScope();
        DimLine frame = Segment(1, along0: 0, along1: 6000, normalY: -1);
        DimLine item = Segment(2, along0: 1000, along1: 4000, normalY: 1);
        PlanWallAxes.Axis pier = new(new XYZ(Mm(2000), Mm(200), 0), new XYZ(1, 0, 0), Mm(1000), 0, 1);
        PlanWallAxes.Axis room = new(new XYZ(Mm(-1000), Mm(3000), 0), new XYZ(1, 0, 0), Mm(8000), 0, 2);

        AxisSpan? shifted = RoomMergePair.TryShiftAwayFromWall(
            MergeFrame.Create(frame, item), new PlanWallAxes.ParallelWallBlock(pier, Mm(200), 300), [pier, room], NoOwn()).Axis;

        Assert.True(shifted.HasValue);
        Assert.Equal(-1, shifted.Value.ShiftNormal.Y, 6);
        Assert.Equal(-100d, UnitManager.FootToWholeMm(shifted.Value.PerpOffset * shifted.Value.ShiftNormal.Y));
    }

    private static DimLineContext NoWalls() => new(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());

    private static DimLineContext GapWallsOnly(params PlanWallAxes.Axis[] walls)
        => new(new View(), new DimensionReferenceCounter(), [], [.. walls.Select(static wall => wall with { HostId = wall.HostId + 1000 })], new TraceIds());

    private static ILookup<long, PlanWallAxes.Axis> NoOwn() => Array.Empty<PlanWallAxes.Axis>().ToLookup(static wall => wall.HostId);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(599, 2)]
    [InlineData(600, 1)]
    public void NearWallShiftNeedsThreeHundredFromFacingParallelWall(int otherWallMm, int expectedCount)
    {
        using var scope = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis otherWall = new(new XYZ(0, Mm(otherWallMm), 0), new XYZ(1, 0, 0), 77, 0, 2);

        var shifted = RoomMergePair.TryShiftAwayFromWall(MergeFrame.Create(first, second),
            new(nearWall, Mm(160), 300), [nearWall, otherWall], NoOwn(), shiftSide: 1);
        Assert.Equal(expectedCount == 1, shifted.Axis is not null);
    }

    [Theory]
    [InlineData(1, "0", 1)]
    [InlineData(2, "-1", 2)]
    public void WallBetweenPairUsesScoreInsteadOfHardRejection(int wallCount, string score, int expectedCount)
    {
        // Segments here share no faces (Duplicates = -1) and touch end to end (EndGap = +1); the minimum keeps the test about WallBetween only.
        using var pairMin = new PairMinScoreScope(pairMin: 2.0 / 9);
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250, normalY: 1);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250, normalY: 1);
        PlanWallAxes.Axis[] walls = wallCount == 1
            ? [new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(4000), 0, 1)]
            : [
                new(new XYZ(0, Mm(50), 0), new XYZ(1, 0, 0), Mm(4000), 0, 1),
                new(new XYZ(0, Mm(-50), 0), new XYZ(1, 0, 0), Mm(4000), 0, 2),
              ];

        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.MergeAcrossRooms([first, second], GapWallsOnly(walls));

        Assert.Equal(expectedCount, merged.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("wall-between"));
        Assert.Equal(double.Parse(score, System.Globalization.CultureInfo.InvariantCulture), MergePairFactors.Of(first, second, walls).WallBetween, 2);
        if (expectedCount == 2)
        {
            Assert.Contains(DimLineJournal.Lines, text => text.Contains("pair-score") && text.Contains(" + WallBetween=-1"));
        }
    }

    [Fact]
    public void NearWallShiftIgnoresParallelWallNotFacingPair()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis farWall = new(new XYZ(Mm(5000), Mm(350), 0), new XYZ(1, 0, 0), 77, 0, 2);

        var shifted = RoomMergePair.TryShiftAwayFromWall(MergeFrame.Create(first, second),
            new(nearWall, Mm(160), 300), [nearWall, farWall], NoOwn(), shiftSide: 1);
        Assert.NotNull(shifted.Axis);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Axis.Value.PerpOffset));
    }

    [Fact]
    public void NearWallShiftIgnoresWallOnSameLine()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis sameLine = new(new XYZ(Mm(-500), 0, 0), new XYZ(1, 0, 0), 77, 0, 2);

        var shifted = RoomMergePair.TryShiftAwayFromWall(MergeFrame.Create(first, second),
            new(nearWall, Mm(160), 300), [nearWall, sameLine], NoOwn(), shiftSide: 1);
        Assert.NotNull(shifted.Axis);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Axis.Value.PerpOffset));
    }

    [Theory]
    [InlineData(45, 212, true)]
    [InlineData(45, 354, false)]
    [InlineData(30, 100, true)]
    [InlineData(90, 100, true)]
    [InlineData(120, 100, true)]
    [InlineData(15, 100, false)]
    public void StitchCornersMeetsAtAxisIntersection(double angleDeg, double offsetMm, bool stitched)
    {
        DimLine horizontal = Segment(1, along0: 0, along1: 900);
        DimLine other = Ray(2, angleDeg, offsetMm);
        List<DimLine> input = [horizontal, other];

        List<DimLine> lines = RoomLineCornerJoin.StitchCorners(input);

        Assert.Equal(stitched ? Mm(1000) : Mm(900), lines[0].AlongMax, 9);
        Assert.Equal(stitched ? Corner.DotProduct(other.Direction) : other.AlongMin, lines[1].AlongMin, 9);
        Assert.Same(horizontal, input[0]);
    }

    [Fact]
    public void StitchCornersSkipsTrimBelowMinimumLength()
    {
        List<DimLine> lines = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 850, along1: 1100), Ray(2, 45, 212)]);

        Assert.Equal(Mm(1100), lines[0].AlongMax, 9);
    }

    [Fact]
    public void StitchCornersStitchesEachEndOnce()
    {
        DimLine late = Ray(3, 135, 212);

        List<DimLine> lines = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 0, along1: 900), Ray(2, 45, 212), late]);

        Assert.Equal(Mm(1000), lines[0].AlongMax, 9);
        Assert.Equal(Corner.DotProduct(lines[1].Direction), lines[1].AlongMin, 9);
        Assert.Equal(late.AlongMin, lines[2].AlongMin, 9);
    }

    [Fact]
    public void StitchCornersSkipsParallelWhenMinAngleIsZero()
    {
        double minDeg = DimensionThresholds.RoomCornerStitchMinDeg;
        DimensionThresholds.RoomCornerStitchMinDeg = 0;
        try
        {
            List<DimLine> lines = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 0, along1: 900), Segment(2, along0: 950, along1: 2000, yMm: 100)]);

            Assert.Equal(Mm(900), lines[0].AlongMax, 9);
            Assert.Equal(Mm(950), lines[1].AlongMin, 9);
        }
        finally
        {
            DimensionThresholds.RoomCornerStitchMinDeg = minDeg;
        }
    }

    private static readonly XYZ Corner = new(Mm(1000), 0, 0);

    [Theory]
    [InlineData(45, 212, "joined")]
    [InlineData(45, 354, "stay gap")]
    [InlineData(90, 100, "joined")]
    [InlineData(15, 100, "stay angle")]
    public void CornerJournalExplainsPairWithActualGeometry(double angleDeg, double offsetMm, string outcome)
    {
        DimLineJournal.Lines.Clear();
        DimLineJournal.CornerJoinDebugEnabled = true;
        try
        {
            _ = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 0, along1: 900), Ray(2, angleDeg, offsetMm)]);

            string row = Assert.Single(DimLineJournal.Lines);
            Assert.StartsWith("04 DIM Rooms ", row);
            if (outcome == "stay angle")
            {
                // Angle-out pairs are tallied into one row instead of a row per pair.
                Assert.Contains("stay angle: #1x#2 15", row);
                return;
            }

            Assert.Contains("#1x#2 corner " + outcome, row);
            Assert.Contains("angle=" + angleDeg.ToString(System.Globalization.CultureInfo.InvariantCulture), row);
            Assert.Contains("gap=", row);
            if (outcome == "joined")
            {
                Assert.Contains("intersection=(1000,0)", row);
            }
        }
        finally
        {
            DimLineJournal.CornerJoinDebugEnabled = false;
        }
    }

    [Fact]
    public void CornerJournalDoesNotLogWithStageDebugDisabled()
    {
        DimLineJournal.Lines.Clear();

        List<DimLine> lines = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 0, along1: 900), Ray(2, 45, 212)]);

        Assert.Equal(Mm(1000), lines[0].AlongMax, 9);
        Assert.Empty(DimLineJournal.Lines);
    }

    [Fact]
    public void CornerJournalExplainsShortLinesAndUsedEnds()
    {
        DimLineJournal.Lines.Clear();
        DimLineJournal.CornerJoinDebugEnabled = true;
        try
        {
            _ = RoomLineCornerJoin.StitchCorners([Segment(1, 850, 1100), Ray(2, 45, 212)]);
            Assert.Contains(DimLineJournal.Lines, row => row.Contains("corner stay invalid-length") && row.Contains("intersection=(1000,0)"));

            DimLineJournal.Lines.Clear();
            _ = RoomLineCornerJoin.StitchCorners([Segment(1, 0, 900), Ray(2, 45, 212), Ray(3, 135, 212)]);
            Assert.Contains(DimLineJournal.Lines, row => row.Contains("#1x#3 corner stay endpoint-used"));
        }
        finally
        {
            DimLineJournal.CornerJoinDebugEnabled = false;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void StitchCornersIgnoresInvisibleLinesWithoutLogging(bool debugEnabled, bool invisibleFirst)
    {
        DimLine first = Segment(1, 0, 900);
        DimLine second = Ray(2, 45, 212);
        if (invisibleFirst)
        {
            first = first with { Weight = BoundaryWeight.Invisible };
        }
        else
        {
            second = second with { Weight = BoundaryWeight.Invisible };
        }

        DimLineJournal.Lines.Clear();
        DimLineJournal.CornerJoinDebugEnabled = debugEnabled;
        try
        {
            List<DimLine> lines = RoomLineCornerJoin.StitchCorners([first, second]);

            Assert.Equal(2, lines.Count);
            Assert.Same(first, lines[0]);
            Assert.Same(second, lines[1]);
            Assert.Empty(DimLineJournal.Lines);
        }
        finally
        {
            DimLineJournal.CornerJoinDebugEnabled = false;
        }
    }

    private static DimLine Ray(int trace, double angleDeg, double offsetMm)
    {
        double rad = angleDeg * Math.PI / 180;
        var direction = new XYZ(Math.Cos(rad), Math.Sin(rad), 0);
        var normal = new XYZ(-direction.Y, direction.X, 0);
        double startAlong = (Corner + (direction * Mm(offsetMm))).DotProduct(direction);
        return new DimLine(direction, normal, startAlong, startAlong + Mm(1000), Corner.DotProduct(normal), [])
        {
            Weight = BoundaryWeight.Brickwork,
            TraceId = trace,
        };
    }

    [Theory]
    [InlineData(2500, 3500, 0.67)]
    [InlineData(3210, 4210, -0.52)]
    [InlineData(3500, 4500, -1.0)]
    [InlineData(1000, 3000, 1.0)]
    public void EndGapScoresNearestEndsOfParentsInMillimeters(double along0, double along1, double expected)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = Segment(1, along0: 0, along1: 2000, yMm: 250, normalY: 1);
        DimLine second = Segment(2, along0: along0, along1: along1, yMm: 250, normalY: 1);

        DimLineJournal.Lines.Clear();
        Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], GapWallsOnly([])));

        Assert.Equal(expected, MergePairFactors.Of(first, second).EndGap, 2);
    }

    private static DimLine Segment(int trace, double along0, double along1, double yMm = 0, int normalY = 1)
        => new DimLine(
            new XYZ(1, 0, 0),
            new XYZ(0, normalY, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm),
            [new RoomRef(new ElementId(Room), 20)])
        {
            Weight = BoundaryWeight.Brickwork,
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(trace)],
        }.WithScore([], 0);
}
