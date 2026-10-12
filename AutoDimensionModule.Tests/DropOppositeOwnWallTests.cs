using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Сквозной DropOpposite: тот же вызов, что у шага Winner — walls для зазора, ownWalls по HostId.
[Xunit.Collection("DimLineJournal")]
public sealed class DropOppositeOwnWallTests
{
    private const long SharedHost = 7;
    private const long WinnerHost = 1;
    private const long LoserHost = 2;
    private const long WinnerRoom = 10;
    private const long LoserRoom = 20;
    private const int WinnerTrace = 11;
    private const int LoserTrace = 22;

    [Fact]
    public void FarOwnWallKeepsBothLines()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(loserWallYmm: 4400);

        Assert.Equal([LoserTrace, WinnerTrace], kept.Select(static line => line.TraceId));
        Assert.DoesNotContain(LoserHost, Ids(kept.Single(static line => line.TraceId == WinnerTrace)));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("wall-axis", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains(" winner ", StringComparison.Ordinal));
    }

    [Fact]
    public void OwnWallWithinLimitDropsLoserAndTakesItsRoomsAndIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(loserWallYmm: 0);

        DimLine winner = Assert.Single(kept);
        Assert.Equal(WinnerTrace, winner.TraceId);
        Assert.Equal([WinnerRoom, LoserRoom], winner.Rooms.Select(static room => room.Id.Value));
        Assert.Contains(WinnerHost, Ids(winner));
        Assert.Contains(SharedHost, Ids(winner));
        Assert.Contains(LoserHost, Ids(winner));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains(" winner ", StringComparison.Ordinal));
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("wall-axis", StringComparison.Ordinal));
    }

    // Победитель с пометкой PerpendicularOnly забирает обычную линию: пометка снимается, как у склейки.
    [Fact]
    public void WinnerTakingOrdinaryLineLosesPerpendicularOnly()
    {
        DimLineJournal.Lines.Clear();
        DimLine loser = Line(LoserTrace, yMm: 0, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [SharedHost, LoserHost], LoserRoom);
        DimLine winner = Line(WinnerTrace, yMm: 400, along0: 1000, along1: 3000, BoundaryWeight.Insulation, [SharedHost, WinnerHost], WinnerRoom) with { PerpendicularOnly = true };
        // Id победителя — перпендикулярные стены: Fresh снимает у PerpendicularOnly только параллельные.
        RoomHoleGridReach.Axis[] ownWalls = [PerpWall(SharedHost), PerpWall(WinnerHost), Wall(0, LoserHost)];

        List<DimLine> kept = RoomBoundaryFilter.DropOpposite([loser, winner], new DimLineContext(new View(), new DimensionReferenceCounter(), ownWalls, [], new TraceIds()));

        Assert.False(Assert.Single(kept).PerpendicularOnly);
    }

    // Короткая линия — утеплитель на y = 400, длинная — вспомогательная на y = 0.
    // Счёт оставляет короткую, поэтому свои стены меряются от y = 400, не от середины.
    private static List<DimLine> Drop(double loserWallYmm)
    {
        DimLine loser = Line(LoserTrace, yMm: 0, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [SharedHost, LoserHost], LoserRoom);
        DimLine winner = Line(WinnerTrace, yMm: 400, along0: 1000, along1: 3000, BoundaryWeight.Insulation, [SharedHost, WinnerHost], WinnerRoom);
        RoomHoleGridReach.Axis[] ownWalls =
        [
            Wall(400, SharedHost),
            Wall(400, WinnerHost),
            Wall(loserWallYmm, LoserHost),
        ];
        return RoomBoundaryFilter.DropOpposite([loser, winner], new DimLineContext(new View(), new DimensionReferenceCounter(), ownWalls, [], new TraceIds()));
    }

    private static DimLine Line(
        int trace,
        double yMm,
        double along0,
        double along1,
        BoundaryWeight weight,
        long[] hosts,
        long roomId)
        => new(
            new XYZ(1, 0, 0),
            new XYZ(0, 1, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm),
            [new RoomRef(new ElementId(roomId), 100, new XYZ(Mm(2000), Mm(200), 0))])
        {
            Weight = weight,
            TraceId = trace,
            OwnBoundaryElementIds = [.. hosts.Select(static host => new ElementId(host))],
        };

    private static RoomHoleGridReach.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, Mm(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static RoomHoleGridReach.Axis PerpWall(long hostId) =>
        new(new XYZ(Mm(2000), 0, 0), new XYZ(0, 1, 0), 10, 0, hostId);

    private static List<long> Ids(DimLine line) => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw)];

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
