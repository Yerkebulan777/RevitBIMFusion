using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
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

    [Theory]
    [InlineData(0.05, true)]
    [InlineData(0.15, false)]
    public void Stage12CrossingUsesTheFaceSelectionAngleTolerance(double degrees, bool expected)
    {
        double angle = degrees * Math.PI / 180;
        var line = new DimLine(XYZ.BasisY, XYZ.BasisX, 0, 100, 0, []);
        var walls = new Dictionary<long, XYZ> { [10] = new XYZ(Math.Cos(angle), Math.Sin(angle), 0) };

        DimLine result = line.WithCrossingWalls([10], walls);

        Assert.Equal(expected, result.BoundaryRawIds.Contains(10));
    }

    [Fact]
    public void Stage12CrossingAddsOnlyIntersectedPerpendicularWallsAndKeepsExistingReasons()
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 100, 0, [])
        {
            OwnBoundaryElementIds = [new ElementId(1)],
            Adopted = new Dictionary<long, string> { [2] = "corner" },
        };
        var walls = new Dictionary<long, XYZ>
        {
            [1] = XYZ.BasisY, [2] = XYZ.BasisY, [3] = XYZ.BasisY, [4] = new XYZ(0, -1, 0),
            [5] = XYZ.BasisX, [6] = new XYZ(1, 1, 0).Normalize(), [7] = XYZ.BasisY,
        };
        long[] crossings = [1, 2, 3, 4, 5, 6, 8];

        DimLine result = line.WithCrossingWalls(crossings, walls);

        Assert.Equal([1L, 2, 3, 4], result.BoundaryRawIds.Order());
        Assert.Equal("corner", result.Adopted[2]);
        Assert.Equal("crossing", result.Adopted[3]);
        Assert.Same(result, result.WithCrossingWalls(crossings, walls));
    }

    [Fact]
    public void HigherScoringShorterLineExtendsOnItsOwnAxisWithoutFlipping()
    {
        DimLine winner = Line(WinnerTrace, 1000, -1, 500, 3500, BoundaryWeight.Brickwork, [], SmallIsoFtSq)
            with { Score = new DimLineScore(0.5, 0, 1000), BuildingCenter = new XYZ(0, Mm(2000), 0) };
        DimLine loser = Line(LoserTrace, 0, 1, 0, 4000, BoundaryWeight.Brickwork, [], SmallIsoFtSq)
            with { Score = new DimLineScore(0, 0, 1000), BuildingCenter = winner.BuildingCenter };

        DimLine kept = Assert.Single(SmallRoom(winner, loser));

        Assert.Equal(WinnerTrace, kept.TraceId);
        Assert.Equal(-Mm(1000), kept.PerpOffset, 1e-9);
        Assert.Equal(-1, kept.ShiftNormal.Y);
        Assert.Equal(0, UnitManager.FootToWholeMm(kept.AlongMin));
        Assert.Equal(4000, UnitManager.FootToWholeMm(kept.AlongMax));
    }

    [Fact]
    public void PlacementRemembersOpposingSmallRoomPair()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(Mm(400), Mm(800), 0), XYZ.BasisY, Mm(300), Mm(50), WinnerHost),
            new(new XYZ(Mm(600), Mm(1400), 0), XYZ.BasisY, Mm(600), Mm(50), LoserHost),
        ];

        Assert.Null(RoomMergePair.GetPlacementWallRejection(winner, walls));
        Assert.StartsWith("side-segment", RoomMergePair.GetPlacementWallRejection(winner with { PerpOffset = -Mm(1250) }, walls));
    }

    [Fact]
    public void OppositePairKeepsWinnerOnItsAxisWithAllIds()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));

        Assert.Equal(WinnerTrace, winner.TraceId);
        Assert.False(winner.PerpendicularOnly);
        Assert.Equal(-Mm(1000), winner.PerpOffset, 1e-9);
        Assert.NotNull(winner.Score);
        Assert.Equal([Room], winner.Rooms.Select(static room => room.Id.Value));
        Assert.Contains(PerpHost, Ids(winner));
        Assert.Contains(WinnerHost, Ids(winner));
        Assert.Contains(LoserHost, Ids(winner));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("small-room", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("small-room score=", StringComparison.Ordinal));
    }

    [Fact]
    public void WallRejectedSmallPairLogsSingleCompactStayRow()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 2000);

        Assert.Equal(2, kept.Count);
        string stay = Assert.Single(DimLineJournal.Lines, static line => line.Contains("small-room stay", StringComparison.Ordinal));
        Assert.Contains("#11+#22 small-room stay wall-axis", stay, StringComparison.Ordinal);
    }

    [Fact]
    public void SmallRoomNearFiveSquareMetresKeepsParallelIdsOnWinningAxis()
    {
        DimLine kept = Assert.Single(DropAt(MidIsoFtSq, winnerYMm: 1000));

        Assert.Equal(WinnerTrace, kept.TraceId);
        Assert.Equal(-Mm(1000), kept.PerpOffset, 1e-9);
        Assert.False(kept.PerpendicularOnly);
        Assert.Contains(WinnerHost, Ids(kept));
        Assert.Contains(LoserHost, Ids(kept));
        Assert.Contains(PerpHost, Ids(kept));
    }

    [Fact]
    public void PerpendicularOnlyLineDropsParallelAfterAttach()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = PerpOnlyLine();

        DimLine attached = winner.WithAdopted([new ElementId(WinnerHost), new ElementId(PerpHost)], "corner");
        DimLine cleaned = attached.WithPerpendicularWallsOnly(raw => [raw == PerpHost ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0)]);

        Assert.Equal([PerpHost], Ids(cleaned));
    }

    [Fact]
    public void PerpendicularWallsOnlyDropsObliqueWall()
    {
        DimLine winner = PerpOnlyLine();
        DimLine attached = winner.WithAdopted([new ElementId(WinnerHost), new ElementId(PerpHost)], "corner");

        DimLine cleaned = attached.WithPerpendicularWallsOnly(raw => [raw == PerpHost ? new XYZ(0, 1, 0) : new XYZ(1, 1, 0).Normalize()]);

        Assert.Equal([PerpHost], Ids(cleaned));
    }

    [Fact]
    public void FreshStripsParallelWallForPerpendicularOnlyLine()
    {
        DimLine winner = PerpOnlyLine();
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 100)], [], new TraceIds());
        DimLine adopted = winner.WithAdopted([new ElementId(WinnerHost)], "reach");

        DimLine fresh = context.PrepareAndScoreLine(adopted);

        Assert.DoesNotContain(WinnerHost, Ids(fresh));
    }

    [Fact]
    public void PerpendicularWallsOnlyKeepsIdsWithoutAxis()
    {
        DimLine winner = PerpOnlyLine();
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
    public void BigRoomLeavesInsulationLineUntouched()
    {
        DimLineJournal.Lines.Clear();
        DimLine line = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], BigIsoFtSq);

        DimLine kept = Assert.Single(SmallRoom(line));

        Assert.Same(line, kept);
        Assert.Equal(BoundaryWeight.Insulation, kept.Weight);
    }

    [Fact]
    public void SameShiftLineWhoseTextFacesTheOtherLoses()
    {
        // Equal OwnWall (both carry PerpHost); only the line at 1000 mm sees the other line on its shift side, so its Crowding is worse.
        // Equal weights keep the comparison about Crowding only: Mass no longer separates the lines.
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost, PerpHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 4600, BoundaryWeight.Auxiliary, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal([LoserTrace], SmallRoom(loser, winner).Select(line => line.TraceId));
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
    public void BigRoomLeavesRoomHoleDuplicatesToDuplicateSelection()
    {
        DimLineJournal.Lines.Clear();
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [LoserHost], BigIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [WinnerHost], BigIsoFtSq);

        List<DimLine> kept = SmallRoom(first, second);

        Assert.Same(first, kept[0]);
        Assert.Same(second, kept[1]);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("roomhole", StringComparison.Ordinal));
    }

    [Fact]
    public void RoomHolesBeyondPerpLimitAreNotPairedInSmallRoom()
    {
        DimLine first = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);
        DimLine second = Line(WinnerTrace, yMm: 3001, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.RoomHole, [PerpHost], MidIsoFtSq);

        Assert.Equal(2, SmallRoom(first, second).Count);
    }

    [Fact]
    public void SameShiftPerpBeyondThresholdKeepsBoth()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 3001, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal(2, SmallRoom(loser, winner).Count);
    }

    [Fact]
    public void OpposingPerpAtFullThresholdStillPairs()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [PerpHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 3000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [PerpHost], SmallIsoFtSq);

        Assert.Single(SmallRoom(loser, winner));
    }

    [Fact]
    public void OpposingPerpBeyondThresholdKeepsBoth()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [PerpHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 3001, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [PerpHost], SmallIsoFtSq);

        Assert.Equal(2, SmallRoom(loser, winner).Count);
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
    public void SideBySideShortLinesMergeOnAxisCloserToOwnWall()
    {
        DimLine left = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 875, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine right = Line(WinnerTrace, yMm: 2000, normalY: -1, along0: 900, along1: 1775, BoundaryWeight.Insulation, [WinnerHost], SmallIsoFtSq);

        DimLine merged = Assert.Single(SmallRoom(left, right));
        Assert.Equal(left.PerpOffset, merged.PerpOffset, 9);
        Assert.Equal(left.ShiftNormal.Y, merged.ShiftNormal.Y);
        Assert.Contains(LoserHost, Ids(merged));
        Assert.Contains(WinnerHost, Ids(merged));
    }

    [Fact]
    public void UnequalLengthsKeepBoth()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 2000, winnerAlong1: 2900);

        Assert.Equal(2, kept.Count);
        Assert.All(kept, static line => Assert.False(line.PerpendicularOnly));
    }

    [Fact]
    public void SmallRoomHandsParallelIdsToNearestCoveringLineOfOtherRoom()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine near = Other(LoserTrace, yMm: 2000, along1: 4000, SmallIsoFtSq);
        DimLine far = Other(33, yMm: 2400, along1: 4000, SmallIsoFtSq);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [far, near]], []);

        Assert.Equal([PerpHost], Ids(rooms[0][0]));
        Assert.True(rooms[0][0].PerpendicularOnly);
        Assert.Contains(WinnerHost, Ids(rooms[1].Single(line => line.TraceId == LoserTrace)));
        Assert.DoesNotContain(WinnerHost, Ids(rooms[1].Single(line => line.TraceId == 33)));
    }

    [Fact]
    public void HandOffReelectsWeightOfBothLines()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        donor = donor with { ElementWeights = new Dictionary<long, BoundaryWeightVote>
        {
            [WinnerHost] = new(BoundaryWeight.Insulation, "вес"),
            [PerpHost] = new(BoundaryWeight.Brickwork, "вес"),
        } };
        DimLine receiver = Other(LoserTrace, yMm: 2000, along1: 4000, SmallIsoFtSq);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [receiver]], []);

        Assert.Equal(BoundaryWeight.Brickwork, rooms[0][0].Weight);
        Assert.Contains(WinnerHost, rooms[1][0].ElementWeights.Keys);
    }

    [Fact]
    public void SmallRoomKeepsIdsWhenNoLineCoversWithinLimit()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine short_ = Other(LoserTrace, yMm: 2000, along1: 2999, SmallIsoFtSq);
        DimLine far = Other(33, yMm: 2501, along1: 4000, SmallIsoFtSq);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [short_, far]], []);

        Assert.Same(donor, rooms[0][0]);
    }

    [Fact]
    public void BigRoomHandsParallelIdsToPerimeterLineOnly()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], BigIsoFtSq);
        DimLine otherRoom = Other(LoserTrace, yMm: 1200, along1: 4000, BigIsoFtSq);
        DimLine perimeter = new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), Mm(0), Mm(4000), Mm(2000), []) { TraceId = 44 };

        (List<List<DimLine>> rooms, List<DimLine> perimeters) = HandOff([[donor], [otherRoom]], [perimeter]);

        Assert.Equal([PerpHost], Ids(rooms[0][0]));
        Assert.DoesNotContain(WinnerHost, Ids(rooms[1][0]));
        Assert.Contains(WinnerHost, Ids(Assert.Single(perimeters)));
    }

    [Fact]
    public void DonorWithOnlyParallelIdsKeepsThem()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost], SmallIsoFtSq);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [Other(LoserTrace, yMm: 2000, along1: 4000, SmallIsoFtSq)]], []);

        Assert.Same(donor, rooms[0][0]);
    }

    [Fact]
    public void LineThatReceivedIdsDoesNotDonate()
    {
        DimLine first = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: 2000, along1: 4000, SmallIsoFtSq, roomId: 21, hosts: [LoserHost, PerpHost]);
        DimLine third = Other(33, yMm: 2500, along1: 4000, SmallIsoFtSq, roomId: 22);

        (List<List<DimLine>> rooms, _) = HandOff([[first], [receiver], [third]], []);

        Assert.Contains(WinnerHost, Ids(rooms[1][0]));
        Assert.Contains(LoserHost, Ids(rooms[1][0]));
        Assert.DoesNotContain(LoserHost, Ids(rooms[2][0]));
    }

    [Fact]
    public void LineThatDonatedIdsDoesNotReceive()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: 1400, along1: 4000, SmallIsoFtSq, roomId: 21);
        DimLine later = Other(33, yMm: 500, along1: 3000, SmallIsoFtSq, roomId: 22, hosts: [LoserHost, PerpHost], along0: 600);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [receiver], [later]], []);

        Assert.DoesNotContain(LoserHost, Ids(rooms[0][0]));
        Assert.Contains(LoserHost, Ids(rooms[1][0]));
    }

    [Fact]
    public void EachParallelWallGoesToItsNearestLine()
    {
        DimLine donor = Line(WinnerTrace, yMm: 500, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [LoserHost, WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine above = Other(50, yMm: 1200, along1: 4000, SmallIsoFtSq, roomId: 21);
        DimLine below = Other(40, yMm: -200, along1: 4000, SmallIsoFtSq, roomId: 22);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [above], [below]], []);

        Assert.Equal([PerpHost], Ids(rooms[0][0]));
        Assert.Contains(WinnerHost, Ids(rooms[1][0]));
        Assert.DoesNotContain(LoserHost, Ids(rooms[1][0]));
        Assert.Contains(LoserHost, Ids(rooms[2][0]));
        Assert.DoesNotContain(WinnerHost, Ids(rooms[2][0]));
    }

    [Fact]
    public void WallWithoutReceiverStaysOnTheDonor()
    {
        // The only receiver is 1400 mm from the wall at y=0 but 2400 mm from the wall at y=1000 (limit 1500).
        DimLine donor = Line(WinnerTrace, yMm: 500, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [LoserHost, WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: -1400, along1: 4000, SmallIsoFtSq, roomId: 21);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [receiver]], []);

        Assert.Contains(LoserHost, Ids(rooms[1][0]));
        Assert.DoesNotContain(WinnerHost, Ids(rooms[1][0]));
        Assert.DoesNotContain(LoserHost, Ids(rooms[0][0]));
        Assert.Contains(WinnerHost, Ids(rooms[0][0]));
        Assert.False(rooms[0][0].PerpendicularOnly);
    }

    [Fact]
    public void EqualGapOnTheSameSideGoesToLowerTraceId()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine high = Other(50, yMm: 1500, along1: 4000, SmallIsoFtSq, roomId: 21);
        DimLine low = Other(40, yMm: 1500, along1: 4000, SmallIsoFtSq, roomId: 22);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [high], [low]], []);

        Assert.Contains(WinnerHost, Ids(rooms[2][0]));
        Assert.DoesNotContain(WinnerHost, Ids(rooms[1][0]));
    }

    [Theory]
    [InlineData(1500, true)]
    [InlineData(1501, false)]
    public void HandOffLimitIncludesExactly3000Mm(double donorYMm, bool handed)
    {
        // The receiver sits 1500 mm from the wall at y=0 on the far side, so only the line-to-line gap (donorY + 1500) decides.
        DimLine donor = Line(WinnerTrace, yMm: donorYMm, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [LoserHost, PerpHost], SmallIsoFtSq);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [Other(LoserTrace, -1500, 4000, SmallIsoFtSq)]], []);

        Assert.Equal(handed, Ids(rooms[1][0]).Contains(LoserHost));
    }

    [Theory]
    [InlineData(1500, true)]
    [InlineData(1501, false)]
    public void ReceiverMustStayWithinOwnWallLimitOfTheHandedWall(double receiverYMm, bool handed)
    {
        // The donor line sits 1000 mm off its own wall (LoserHost at y=0), so the receiver can be close to the line yet far from that wall.
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [LoserHost, PerpHost], SmallIsoFtSq);

        (List<List<DimLine>> rooms, _) = HandOff([[donor], [Other(LoserTrace, receiverYMm, 4000, SmallIsoFtSq)]], []);

        Assert.Equal(handed, Ids(rooms[1][0]).Contains(LoserHost));
    }

    [Fact]
    public void SmallRoomHandsIdsToAnyLineIncludingOwnRoomAndPerimeter()
    {
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine sameRoom = Other(LoserTrace, yMm: 1400, along1: 4000, SmallIsoFtSq, roomId: Room);
        DimLine perimeter = new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), Mm(0), Mm(4000), Mm(600), []) { TraceId = 44 };

        (_, List<DimLine> perimeters) = HandOff([[donor]], [perimeter]);
        List<List<DimLine>> rooms;
        Assert.Contains(WinnerHost, Ids(Assert.Single(perimeters)));

        (rooms, _) = HandOff([[donor], [sameRoom]], []);
        Assert.Contains(WinnerHost, Ids(rooms[1][0]));
    }

    [Fact]
    public void LineWithObliqueWallKeepsItsIds()
    {
        const long Oblique = 7;
        DimLine donor = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost, Oblique], SmallIsoFtSq);
        PlanWallAxes.Axis diagonal = new(new XYZ(0, Mm(500), 0), new XYZ(1, 1, 0).Normalize(), 10, 0, Oblique);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0), diagonal], [], new TraceIds());

        (List<List<DimLine>> rooms, _) = RoomIdHandOff.Apply([[donor], [Other(LoserTrace, yMm: 2000, along1: 4000, SmallIsoFtSq)]], [], context);

        Assert.Same(donor, rooms[0][0]);
    }

    [Theory]
    [InlineData(-800, true)]
    [InlineData(-700, true)]
    public void HandOffIgnoresWallToWallSpanAcrossReceiverAxis(double receiverWallMm, bool expectedHanded)
    {
        DimLine donor = Line(WinnerTrace, yMm: 800, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: 0, along1: 4000, SmallIsoFtSq, hosts: [LoserHost]);
        var context = new DimLineContext(
            new View(),
            new DimensionReferenceCounter(),
            [Wall(800, WinnerHost), Wall(receiverWallMm, LoserHost), PerpWall(2000, PerpHost, 0)],
            [],
            new TraceIds());

        (List<List<DimLine>> rooms, _) = RoomIdHandOff.Apply([[donor], [receiver]], [], context);

        Assert.Equal(expectedHanded, Ids(rooms[1][0]).Contains(WinnerHost));
        Assert.Equal(!expectedHanded, Ids(rooms[0][0]).Contains(WinnerHost));
    }

    [Fact]
    public void HandOffAllowsWallOnSameSideWhenReceiverSpanIsAlreadyWide()
    {
        const long SecondReceiverHost = 6;
        DimLine donor = Line(WinnerTrace, yMm: 500, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: 0, along1: 4000, SmallIsoFtSq, hosts: [LoserHost, SecondReceiverHost]);
        var context = new DimLineContext(
            new View(),
            new DimensionReferenceCounter(),
            [Wall(500, WinnerHost), Wall(-1000, LoserHost), Wall(700, SecondReceiverHost), PerpWall(2000, PerpHost, 0)],
            [],
            new TraceIds());

        (List<List<DimLine>> rooms, _) = RoomIdHandOff.Apply([[donor], [receiver]], [], context);

        Assert.Contains(WinnerHost, Ids(rooms[1][0]));
    }

    [Fact]
    public void HandOffAllowsOppositeSideParallelWallWhenReceiverOnlyHasPerpendicularWall()
    {
        DimLine donor = Line(WinnerTrace, yMm: 900, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: 0, along1: 4000, SmallIsoFtSq, hosts: [LoserHost]);
        PlanWallAxes.Axis receiverPerp = new(new XYZ(Mm(2000), Mm(-1900), 0), new XYZ(0, 1, 0), Mm(1000), 0, LoserHost);
        var context = new DimLineContext(
            new View(),
            new DimensionReferenceCounter(),
            [Wall(900, WinnerHost), receiverPerp, PerpWall(2000, PerpHost, 0)],
            [],
            new TraceIds());

        (List<List<DimLine>> rooms, _) = RoomIdHandOff.Apply([[donor], [receiver]], [], context);

        Assert.Contains(WinnerHost, Ids(rooms[1][0]));
        Assert.DoesNotContain(WinnerHost, Ids(rooms[0][0]));
    }

    [Fact]
    public void HandOffRefusesAuxiliaryWallBeyondLimitAndIgnoresAuxiliaryReceiverWallInSpan()
    {
        DimLine auxDonor = Line(WinnerTrace, yMm: 1600, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Auxiliary, [WinnerHost, PerpHost], SmallIsoFtSq);
        DimLine receiver = Other(LoserTrace, yMm: 0, along1: 4000, SmallIsoFtSq, hosts: [LoserHost]);
        var farContext = new DimLineContext(
            new View(),
            new DimensionReferenceCounter(),
            [Wall(1600, WinnerHost) with { IsAuxiliary = true }, Wall(0, LoserHost), PerpWall(2000, PerpHost, 0)],
            [],
            new TraceIds());

        (List<List<DimLine>> blockedRooms, _) = RoomIdHandOff.Apply([[auxDonor], [receiver]], [], farContext);
        Assert.DoesNotContain(WinnerHost, Ids(blockedRooms[1][0]));

        DimLine mainDonor = Line(WinnerTrace, yMm: 900, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);
        var auxOppositeContext = new DimLineContext(
            new View(),
            new DimensionReferenceCounter(),
            [Wall(900, WinnerHost), Wall(-900, LoserHost) with { IsAuxiliary = true }, PerpWall(2000, PerpHost, 0)],
            [],
            new TraceIds());

        (List<List<DimLine>> allowedRooms, _) = RoomIdHandOff.Apply([[mainDonor], [receiver]], [], auxOppositeContext);
        Assert.Contains(WinnerHost, Ids(allowedRooms[1][0]));
    }

    [Fact]
    public void ReversedDirectionStillPairs()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: -4000, along1: 0, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq, directionX: -1);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 4600, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal(WinnerTrace, Assert.Single(SmallRoom(loser, winner)).TraceId);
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

    [Fact]
    public void ScoreAllLinesScoresBigSmallAndPerimeterTogether()
    {
        DimLine big = Line(101, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Brickwork, [LoserHost], BigIsoFtSq);
        DimLine small = Line(102, yMm: 500, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Brickwork, [WinnerHost], SmallIsoFtSq);
        DimLine perimeter = new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), Mm(0), Mm(4000), Mm(1000), [])
        {
            Weight = BoundaryWeight.Insulation,
            TraceId = 103,
            OwnBoundaryElementIds = [new ElementId(PerpHost)],
        };
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());

        (List<List<DimLine>> rooms, List<DimLine> scoredPerimeter) =
            RoomBoundaryFilter.ScoreAllLines([[big], [small]], [perimeter], context);

        DimLine scoredBig = Assert.Single(rooms[0]);
        DimLine scoredSmall = Assert.Single(rooms[1]);
        DimLine scoredPerim = Assert.Single(scoredPerimeter);
        Assert.NotNull(scoredBig.Score);
        Assert.NotNull(scoredSmall.Score);
        Assert.NotNull(scoredPerim.Score);
        // Line 101 sees 102 and 103 on its +Y side; line 103 has nothing above it, so its Crowding is higher.
        Assert.True(scoredBig.Score.Value.Crowding < scoredPerim.Score.Value.Crowding);
    }

    [Fact]
    public void RefreshCrossPlanCrowdingUpdatesPerimeterAfterSmallRoomRemoval()
    {
        DimLine obstacle = Line(101, yMm: 500, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Brickwork, [LoserHost], SmallIsoFtSq);
        DimLine perimeter = new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), Mm(0), Mm(4000), Mm(0), [])
        {
            Weight = BoundaryWeight.Insulation,
            TraceId = 102,
            OwnBoundaryElementIds = [new ElementId(PerpHost)],
        };
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());

        (_, List<DimLine> scoredPerimeter) =
            RoomBoundaryFilter.ScoreAllLines([[obstacle]], [perimeter], context);
        double crowdingWithObstacle = Assert.Single(scoredPerimeter).Score!.Value.Crowding;

        (List<DimLine> refreshedRooms, List<DimLine> refreshedPerimeter) =
            RoomBoundaryFilter.RefreshCrossPlanCrowding([], scoredPerimeter, context);

        Assert.Empty(refreshedRooms);
        double crowdingWithoutObstacle = Assert.Single(refreshedPerimeter).Score!.Value.Crowding;
        Assert.True(crowdingWithoutObstacle > crowdingWithObstacle);
    }

    [Fact]
    public void OpposingSmallRoomMergeKeepsLongWinnerNormalAndStripsFarAuxiliaryWall()
    {
        const long FarAuxHost = 777;
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 0, along1: 1600, BoundaryWeight.Brickwork, [WinnerHost], SmallIsoFtSq) with
        {
            Score = new DimLineScore(1, 0, 50),
        };
        DimLine loser = Line(LoserTrace, yMm: 1000, normalY: -1, along0: 0, along1: 3000, BoundaryWeight.Auxiliary, [FarAuxHost], SmallIsoFtSq) with
        {
            Score = new DimLineScore(-1, 0, 10),
        };
        PlanWallAxes.Axis[] own = [Wall(1000, WinnerHost), Wall(-600, FarAuxHost) with { IsAuxiliary = true }];
        PlanWallAxes.Axis[] gapWalls = [Wall(1400, 999)];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), own, gapWalls, new TraceIds());

        DimLine merged = Assert.Single(RoomLineMerger.MergeInsideRoom(
            [loser, winner], context, DimensionThresholds.CollinearGapMm, DimensionThresholds.SmallRoomCollinearPerpMm, smallRoom: true));

        Assert.Equal(1, merged.ShiftNormal.Y, 9);
        Assert.DoesNotContain(FarAuxHost, merged.BoundaryRawIds);
    }

    private static DimLine PerpOnlyLine() => Assert.Single(Drop(smallRoom: true, winnerYMm: 1000)) with { PerpendicularOnly = true };

    private static DimLine Other(int trace, double yMm, double along1, double isoFtSq, long roomId = Room + 1, long[]? hosts = null, double along0 = 0)
        => Line(trace, yMm, normalY: 1, along0: along0, along1: along1, BoundaryWeight.Brickwork, hosts ?? [100 + trace], isoFtSq) with
        {
            Rooms = [new RoomRef(new ElementId(roomId), isoFtSq)],
        };

    private static (List<List<DimLine>> Rooms, List<DimLine> Perimeter) HandOff(List<List<DimLine>> rooms, List<DimLine> perimeter)
        => RoomIdHandOff.Apply(
            rooms, perimeter, new DimLineContext(new View(), new DimensionReferenceCounter(), [Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0)], [], new TraceIds()));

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
            [new RoomRef(new ElementId(Room), isoFtSq)])
        {
            Weight = weight,
            TraceId = trace,
            OwnBoundaryElementIds = [.. hosts.Select(static host => new ElementId(host))],
            ElementWeights = hosts.ToDictionary(static host => host, host => new BoundaryWeightVote(weight, "вес")),
            Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(Mm(along0) * directionX, Mm(yMm), 0), new XYZ(Mm(along1) * directionX, Mm(yMm), 0))],
        };

    private static PlanWallAxes.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, Mm(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static PlanWallAxes.Axis PerpWall(double xMm, long hostId, double halfWidthMm) =>
        new(new XYZ(Mm(xMm), 0, 0), new XYZ(0, 1, 0), 10, Mm(halfWidthMm), hostId);

    private static List<long> Ids(DimLine line) => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw)];
}
