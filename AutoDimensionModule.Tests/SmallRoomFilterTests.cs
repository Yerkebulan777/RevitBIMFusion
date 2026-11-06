using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Xunit.Collection("DimLineJournal")]
public sealed class SmallRoomFilterTests
{
    private const long WinnerHost = 1;
    private const long LoserHost = 2;
    private const long PerpHost = 3;
    private const long Room = 10;
    private const int WinnerTrace = 11;
    private const int LoserTrace = 22;

    private const double SmallIsoFtSq = 20;
    private const double MidIsoFtSq = 43;
    private const double BigIsoFtSq = 120;

    [Fact]
    public void OppositePairKeepsWinnerWithOnlyPerpendicularIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 1000);

        DimLine winner = Assert.Single(kept);
        Assert.Equal(LoserTrace, winner.TraceId);
        Assert.Equal(-Mm(1000), winner.PerpOffset, 1e-9);
        Assert.Equal(-1, winner.ShiftNormal.Y, 1e-9);
        Assert.NotNull(winner.Score);
        Assert.Equal([Room], winner.Rooms.Select(static room => room.Id.Value));
        Assert.Contains(PerpHost, Ids(winner));
        Assert.DoesNotContain(WinnerHost, Ids(winner));
        Assert.DoesNotContain(LoserHost, Ids(winner));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("small-room", StringComparison.Ordinal));
    }

    [Fact]
    public void MidAreaWinnerKeepsParallelIdsOnLoserAxis()
    {
        DimLine kept = Assert.Single(DropAt(MidIsoFtSq, winnerYMm: 1000));

        Assert.Equal(LoserTrace, kept.TraceId);
        Assert.Equal(-Mm(1000), kept.PerpOffset, 1e-9);
        Assert.False(kept.PerpendicularOnly);
        Assert.Contains(WinnerHost, Ids(kept));
        Assert.Contains(LoserHost, Ids(kept));
        Assert.Contains(PerpHost, Ids(kept));
    }

    [Fact]
    public void WinnerGetsCrossingPerpendicularWallInsteadOfEmptyIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 1000, winnerHosts: [WinnerHost], perpHalfWidthMm: 100);

        DimLine winner = Assert.Single(kept);
        Assert.Equal([PerpHost], Ids(winner));
        Assert.Equal("reach", winner.Adopted[PerpHost]);
    }

    [Fact]
    public void WinnerIsPerpendicularOnlyAndDropsParallelAfterAttach()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));
        Assert.True(winner.PerpendicularOnly);

        DimLine attached = winner.WithAdopted([new ElementId(WinnerHost), new ElementId(PerpHost)], "corner");
        DimLine cleaned = attached.WithPerpendicularWallsOnly(raw => [raw == PerpHost ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0)]);

        Assert.Equal([PerpHost], Ids(cleaned));
        Assert.Contains(WinnerHost, cleaned.StrippedIds);
    }

    [Fact]
    public void PerpendicularWallsOnlyDropsObliqueWall()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));
        DimLine attached = winner.WithAdopted([new ElementId(WinnerHost), new ElementId(PerpHost)], "corner");

        DimLine cleaned = attached.WithPerpendicularWallsOnly(raw => [raw == PerpHost ? new XYZ(0, 1, 0) : new XYZ(1, 1, 0).Normalize()]);

        Assert.Equal([PerpHost], Ids(cleaned));
    }

    [Fact]
    public void FreshStripsParallelWallForPerpendicularOnlyLine()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 100)], [], new TraceIds());
        DimLine adopted = winner.WithAdopted([new ElementId(WinnerHost)], "reach");

        DimLine fresh = context.PrepareAndScoreLine(adopted);

        Assert.DoesNotContain(WinnerHost, Ids(fresh));
        Assert.Contains(WinnerHost, fresh.StrippedIds);
    }

    [Fact]
    public void PerpendicularWallsOnlyKeepsIdsWithoutAxis()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));
        DimLine cleaned = winner.WithPerpendicularWallsOnly(static _ => []);

        Assert.Same(winner, cleaned);
    }

    [Fact]
    public void BigRoomLeavesLinesUntouched()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], BigIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Brickwork, [WinnerHost, PerpHost], BigIsoFtSq);
        List<DimLine> kept = SmallRoom(first, second);

        Assert.Equal(2, kept.Count);
        Assert.Same(first, kept[0]);
        Assert.Same(second, kept[1]);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("small-room", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("skip-pairs", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("skip-pairs 11.15", StringComparison.Ordinal));
    }

    [Fact]
    public void SameShiftAndTiedScoresKeepBoth()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 4600, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal([LoserTrace, WinnerTrace], SmallRoom(loser, winner).Select(line => line.TraceId));
    }

    [Fact]
    public void FarPerpAtThresholdStillPairs()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 3000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Single(SmallRoom(loser, winner));
    }

    [Fact]
    public void TieInPairPassKeepsBothWithoutUsingTraceId()
    {
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Insulation, [LoserHost], SmallIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Insulation, [LoserHost], SmallIsoFtSq);

        Assert.Equal([LoserTrace, WinnerTrace], SmallRoom(first, second).Select(line => line.TraceId));
        Assert.Equal([WinnerTrace, LoserTrace], SmallRoom(second, first).Select(line => line.TraceId));
    }

    [Fact]
    public void RoomHoleOppositeTieKeepsUpNormalWithoutAdoptingIds()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(11, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], MidIsoFtSq);
        DimLine second = Line(22, yMm: 1000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [WinnerHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        DimLine winner = Assert.Single(RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds())));

        Assert.Equal(11, winner.TraceId);
        Assert.Equal([LoserHost], Ids(winner));
        Assert.Equal("roomhole-dup #22", winner.Oppose);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleOppositeDropsInBigRoomToo()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(11, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], BigIsoFtSq);
        DimLine second = Line(22, yMm: 1000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [WinnerHost], BigIsoFtSq);
        DimLine other = Line(33, yMm: 500, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Brickwork, [PerpHost], BigIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second, other], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.Equal(first.TraceId, kept[0].TraceId);
        Assert.Equal(first.PerpOffset, kept[0].PerpOffset);
        Assert.Equal(Ids(first), Ids(kept[0]));
        Assert.Equal("roomhole-dup #22", kept[0].Oppose);
        Assert.Same(other, kept[1]);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
    }

    [Fact]
    public void BigRoomRoomHoleKeepsCrowdingAndLogsIt()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(11, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [], BigIsoFtSq);
        DimLine second = Line(22, yMm: 500, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [], BigIsoFtSq);

        DimLine kept = Assert.Single(RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds())));

        Assert.Equal(11, kept.TraceId);
        Assert.Equal(-0.6, kept.Score!.Value.Crowding, 9);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("crowd -0.6/-0.6", StringComparison.Ordinal));
    }

    [Fact]
    public void BigRoomMixedWeightsWriteNoRoomHoleSkip()
    {
        DimLineJournal.Lines.Clear();
        DimLine hole = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], BigIsoFtSq);
        DimLine brick = Line(WinnerTrace, yMm: 2000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Brickwork, [WinnerHost], BigIsoFtSq);
        DimLine hole2 = Line(33, yMm: 5000, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], BigIsoFtSq);

        List<DimLine> kept = SmallRoom(hole, brick, hole2);

        Assert.Equal(3, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("weight", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleOppositeBeyondHalfThresholdStillDrops()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(11, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        DimLine second = Line(22, yMm: 2000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(2000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        DimLine winner = Assert.Single(RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds())));

        Assert.Equal(11, winner.TraceId);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleOppositeBeyondFullThresholdKeepsBoth()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 3001, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(3001, WinnerHost), PerpWall(2000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("perp", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleAgainstBrickworkOppositeKeepsBoth()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], MidIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 2000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Brickwork, [WinnerHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(2000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("weight", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleUnequalEndsKeepBothWithSkipNote()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 3600, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 525, normalY: -1, along0: 5000, along1: 5525, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(525, WinnerHost), PerpWall(7000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("ends", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleSameShiftKeepsBothWithSkipNote()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 5500, along1: 7500, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(7000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("normals", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleOwnWallsCheckedOnLoserAxis()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(11, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost, WinnerHost], MidIsoFtSq);
        DimLine second = Line(22, yMm: 1000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(500, WinnerHost), Wall(2000, LoserHost), PerpWall(2000, PerpHost, 0)];

        DimLine winner = Assert.Single(RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds())));

        Assert.Equal(11, winner.TraceId);
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHoleAngleKeepBothWithSkipNote()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        DimLine second = new(
            new XYZ(0, 1, 0),
            new XYZ(0, -1, 0),
            Mm(0),
            Mm(4000),
            Mm(-2000),
            [new RoomRef(new ElementId(Room), MidIsoFtSq, new XYZ(Mm(2000), Mm(500), 0))])
        {
            Weight = BoundaryWeight.RoomHole,
            TraceId = WinnerTrace,
            OwnBoundaryElementIds = [new ElementId(PerpHost)],
            Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(Mm(2000), Mm(0), 0), new XYZ(Mm(2000), Mm(4000), 0))],
        };
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [first, second], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("angle", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHolePairRefusedByOwnWallKeepsBothWithSkipNote()
    {
        DimLineJournal.Lines.Clear();
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], MidIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.RoomHole, [WinnerHost, PerpHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(3000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [loser, winner], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole-dup", StringComparison.Ordinal));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("roomhole-skip", StringComparison.Ordinal)
            && line.Contains("wall-axis", StringComparison.Ordinal));
    }

    [Fact]
    public void SameShiftPerpBeyondThresholdKeepsBoth()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 3001, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal(2, SmallRoom(loser, winner).Count);
    }

    [Fact]
    public void OpposingPerpAtHalfThresholdStillPairs()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1500));

        Assert.True(winner.PerpendicularOnly);
        Assert.DoesNotContain(WinnerHost, Ids(winner));
    }

    [Fact]
    public void OpposingPerpBeyondHalfThresholdKeepsBoth()
    {
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 1501);

        Assert.Equal(2, kept.Count);
    }

    [Fact]
    public void EndMergeJoinsCollinearGapAfterPairPass()
    {
        DimLine left = Line(1, yMm: 0, normalY: 1, along0: 0, along1: 1000, BoundaryWeight.Brickwork, [LoserHost], SmallIsoFtSq);
        DimLine right = Line(2, yMm: 0, normalY: 1, along0: 1700, along1: 2700, BoundaryWeight.Brickwork, [WinnerHost], SmallIsoFtSq);

        DimLine merged = Assert.Single(SmallRoom(left, right));

        Assert.Equal(0, UnitManager.FootToWholeMm(merged.AlongMin));
        Assert.Equal(2700, UnitManager.FootToWholeMm(merged.AlongMax));
    }

    [Fact]
    public void EndAtGapStillPairs()
    {
        DimLineJournal.Lines.Clear();
        Assert.Single(Drop(smallRoom: true, winnerYMm: 1000, winnerAlong1: 3000));
    }

    [Fact]
    public void SideBySideShortLinesKeepBoth()
    {
        DimLine left = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 875, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine right = Line(WinnerTrace, yMm: 2000, normalY: -1, along0: 900, along1: 1775, BoundaryWeight.Insulation, [WinnerHost], SmallIsoFtSq);

        Assert.Equal(2, SmallRoom(left, right).Count);
    }

    [Fact]
    public void UnequalLengthsKeepBoth()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 2000, winnerAlong1: 2900);

        Assert.Equal(2, kept.Count);
        Assert.All(kept, static line => Assert.True(line.PerpendicularOnly));
        Assert.DoesNotContain(LoserHost, kept.SelectMany(Ids));
        Assert.DoesNotContain(WinnerHost, kept.SelectMany(Ids));
    }

    [Fact]
    public void SingleLineDropsParallelWall()
    {
        DimLine line = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        DimLine kept = Assert.Single(SmallRoom(line));

        Assert.True(kept.PerpendicularOnly);
        Assert.Equal([PerpHost], Ids(kept));
    }

    [Fact]
    public void ReversedDirectionStillPairs()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: -4000, along1: 0, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq, directionX: -1);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 4600, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal(LoserTrace, Assert.Single(SmallRoom(loser, winner)).TraceId);
    }

    [Fact]
    public void WithoutParallelWallsKeepsArcWall()
    {
        const long ArcHost = 5;
        DimLine line = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, ArcHost], SmallIsoFtSq)
            with { PerpendicularOnly = true };
        ILookup<long, PlanWallAxes.Axis> own = new[]
        {
            Wall(1000, WinnerHost),
            Wall(900, ArcHost),
            new PlanWallAxes.Axis(new XYZ(0, Mm(900), 0), new XYZ(1, 1, 0).Normalize(), 10, 0, ArcHost),
        }.ToLookup(static axis => axis.HostId);

        DimLine clean = line.WithoutParallelWalls(own);

        Assert.Equal([ArcHost], Ids(clean));
        Assert.Contains(WinnerHost, clean.StrippedIds);
    }

    [Fact]
    public void WinnerTakesLoserStrippedIds()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq)
            with { StrippedIds = [99] };
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 4600, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        DimLine kept = Assert.Single(SmallRoom(loser, winner));

        Assert.Equal(LoserTrace, kept.TraceId);
        Assert.Contains(99L, kept.StrippedIds);
    }

    [Fact]
    public void PairRefusedWhenKeptAxisIsFarFromOwnWall()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], MidIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], MidIsoFtSq);
        PlanWallAxes.Axis[] extendAxes = [Wall(0, LoserHost), Wall(3000, WinnerHost), PerpWall(2000, PerpHost, 0)];

        List<DimLine> kept = RoomBoundaryFilter.FilterSmallRoomLines(
            [loser, winner], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));

        Assert.Equal(2, kept.Count);
    }

    private static List<DimLine> SmallRoom(params DimLine[] lines)
        => RoomBoundaryFilter.FilterSmallRoomLines(
            lines, new DimLineContext(new View(), new DimensionReferenceCounter(), [Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0)], [], new TraceIds()));

    private static List<DimLine> Drop(bool smallRoom, double winnerYMm, long[]? winnerHosts = null, double perpHalfWidthMm = 0, double winnerAlong1 = 4600)
        => DropAt(smallRoom ? SmallIsoFtSq : BigIsoFtSq, winnerYMm, winnerHosts, perpHalfWidthMm, winnerAlong1);

    private static List<DimLine> DropAt(double isoFtSq, double winnerYMm, long[]? winnerHosts = null, double perpHalfWidthMm = 0, double winnerAlong1 = 4600)
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], isoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: winnerYMm, normalY: -1, along0: 500, along1: winnerAlong1, BoundaryWeight.Insulation, winnerHosts ?? [WinnerHost, PerpHost], isoFtSq);
        PlanWallAxes.Axis[] extendAxes =
        [
            Wall(0, LoserHost),
            Wall(winnerYMm, WinnerHost),
            PerpWall(2000, PerpHost, perpHalfWidthMm),
        ];
        return RoomBoundaryFilter.FilterSmallRoomLines([loser, winner], new DimLineContext(new View(), new DimensionReferenceCounter(), extendAxes, [], new TraceIds()));
    }

    private static DimLine Line(
        int trace,
        double yMm,
        int normalY,
        double along0,
        double along1,
        BoundaryWeight weight,
        long[] hosts,
        double isoFtSq,
        int directionX = 1)
        => new(
            new XYZ(directionX, 0, 0),
            new XYZ(0, normalY, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm * normalY),
            [new RoomRef(new ElementId(Room), isoFtSq, new XYZ(Mm(2000), Mm(500), 0))])
        {
            Weight = weight,
            TraceId = trace,
            OwnBoundaryElementIds = [.. hosts.Select(static host => new ElementId(host))],
            Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(Mm(along0) * directionX, Mm(yMm), 0), new XYZ(Mm(along1) * directionX, Mm(yMm), 0))],
        };

    private static PlanWallAxes.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, Mm(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static PlanWallAxes.Axis PerpWall(double xMm, long hostId, double halfWidthMm) =>
        new(new XYZ(Mm(xMm), 0, 0), new XYZ(0, 1, 0), 10, Mm(halfWidthMm), hostId);

    private static List<long> Ids(DimLine line) => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw)];

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
