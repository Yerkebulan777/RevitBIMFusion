using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Проход в малом помещении: та же сигнатура, что у шага, — gapWalls для зазора, extendAxes для своих стен и перпендикуляров.
[Xunit.Collection("DimLineJournal")]
public sealed class SmallWinnerFilterTests
{
    private const long WinnerHost = 1;
    private const long LoserHost = 2;
    private const long PerpHost = 3;
    private const long Room = 10;
    private const int WinnerTrace = 11;
    private const int LoserTrace = 22;

    // Изопериметрическая площадь в кв. футах: 20 ≈ 1,86 м² (малое), 100 ≈ 9,29 м² (большое).
    private const double SmallIsoFtSq = 20;
    private const double BigIsoFtSq = 100;

    [Fact]
    public void OppositePairKeepsWinnerWithOnlyPerpendicularIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000);

        DimLine winner = Assert.Single(kept);
        Assert.Equal(WinnerTrace, winner.TraceId);
        Assert.Equal([Room], winner.Rooms.Select(static room => room.Id.Value));
        Assert.Contains(PerpHost, Ids(winner));
        Assert.DoesNotContain(WinnerHost, Ids(winner));
        Assert.DoesNotContain(LoserHost, Ids(winner));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("small-winner", StringComparison.Ordinal));
    }

    // Своих перпендикулярных Id у победителя нет: стена, чья ось пересекает его отрезок, приходит из зоны дотягивания.
    [Fact]
    public void WinnerGetsCrossingPerpendicularWallInsteadOfEmptyIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000, winnerHosts: [WinnerHost], perpHalfWidthMm: 100);

        DimLine winner = Assert.Single(kept);
        Assert.Equal([PerpHost], Ids(winner));
        Assert.Equal("reach", winner.Adopted[PerpHost]);
    }

    // Attach после угла и пробы возвращает торец параллельной стены у проёма: победитель малого помещения его снимает.
    [Fact]
    public void WinnerIsPerpendicularOnlyAndDropsParallelAfterAttach()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = Assert.Single(Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000));
        Assert.True(winner.PerpendicularOnly);

        DimLine attached = winner.WithAdopted([new ElementId(WinnerHost), new ElementId(PerpHost)], "corner");
        DimLine cleaned = attached.WithPerpendicularWallsOnly(raw => [raw == PerpHost ? new XYZ(0, 1, 0) : new XYZ(1, 0, 0)]);

        Assert.Equal([PerpHost], Ids(cleaned));
        Assert.Contains(WinnerHost, cleaned.StrippedIds);
    }

    [Fact]
    public void PerpendicularWallsOnlyDropsObliqueWall()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000));
        DimLine attached = winner.WithAdopted([new ElementId(WinnerHost), new ElementId(PerpHost)], "corner");

        DimLine cleaned = attached.WithPerpendicularWallsOnly(raw => [raw == PerpHost ? new XYZ(0, 1, 0) : new XYZ(1, 1, 0).Normalize()]);

        Assert.Equal([PerpHost], Ids(cleaned));
    }

    // WithFresh снимает параллельную стену, принятую после шага 07 (reach, склейка, победитель 12), до счёта.
    [Fact]
    public void WithFreshStripsParallelWallForPerpendicularOnlyLine()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000));
        ILookup<long, RoomHoleGridReach.Axis> own = new[] { Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 100) }.ToLookup(static axis => axis.HostId);
        DimLine adopted = winner.WithAdopted([new ElementId(WinnerHost)], "reach");

        DimLine fresh = adopted.WithFresh(new View(), new DimensionReferenceCounter(), [], own);

        Assert.DoesNotContain(WinnerHost, Ids(fresh));
        Assert.Contains(WinnerHost, fresh.StrippedIds);
    }

    [Fact]
    public void PerpendicularWallsOnlyKeepsIdsWithoutAxis()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000));
        DimLine cleaned = winner.WithPerpendicularWallsOnly(static _ => []);

        Assert.Same(winner, cleaned);
    }

    [Fact]
    public void BigRoomLeavesLinesUntouched()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: false, loserNormalY: -1, winnerYMm: 1000);

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("small-winner", StringComparison.Ordinal));
    }

    [Fact]
    public void SameShiftNormalsKeepBoth()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, loserNormalY: 1, winnerYMm: 1000);

        Assert.Equal(2, kept.Count);
    }

    // Порога поперёк нет: встречные линии вытянутого малого помещения (3120×875) — тоже пара.
    [Fact]
    public void FarPerpStillPairs()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = Assert.Single(Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1600));

        Assert.True(winner.PerpendicularOnly);
        Assert.DoesNotContain(WinnerHost, Ids(winner));
    }

    // Конец ровно на CollinearGapMm (1000 мм) от конца соседки: порог берётся, пара.
    [Fact]
    public void EndAtGapStillPairs()
    {
        DimLineJournal.Lines.Clear();
        Assert.Single(Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000, winnerAlong1: 3000));
    }

    // Конец короче соседки больше чем на CollinearGapMm (1000 мм): линии разные, не пара.
    [Fact]
    public void UnequalLengthsKeepBoth()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, loserNormalY: -1, winnerYMm: 1000, winnerAlong1: 2900);

        Assert.Equal(2, kept.Count);
    }

    // Короткая линия — утеплитель на y победителя, длинная — вспомогательная на y = 0.
    private static List<DimLine> Drop(bool smallRoom, int loserNormalY, double winnerYMm, long[]? winnerHosts = null, double perpHalfWidthMm = 0, double winnerAlong1 = 3500)
    {
        double iso = smallRoom ? SmallIsoFtSq : BigIsoFtSq;
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: loserNormalY, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], iso);
        DimLine winner = Line(WinnerTrace, yMm: winnerYMm, normalY: 1, along0: 500, along1: winnerAlong1, BoundaryWeight.Insulation, winnerHosts ?? [WinnerHost, PerpHost], iso);
        RoomHoleGridReach.Axis[] extendAxes =
        [
            Wall(0, LoserHost),
            Wall(winnerYMm, WinnerHost),
            PerpWall(2000, PerpHost, perpHalfWidthMm),
        ];
        return RoomBoundaryFilter.DropSmallOpposite([loser, winner], new View(), new DimensionReferenceCounter(), new RoomBoundaryFilter.SmallRoomWalls(extendAxes, []));
    }

    private static DimLine Line(
        int trace,
        double yMm,
        int normalY,
        double along0,
        double along1,
        BoundaryWeight weight,
        long[] hosts,
        double isoFtSq)
        => new(
            new XYZ(1, 0, 0),
            new XYZ(0, normalY, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm),
            [new RoomRef(new ElementId(Room), isoFtSq, new XYZ(Mm(2000), Mm(500), 0))])
        {
            Weight = weight,
            TraceId = trace,
            OwnBoundaryElementIds = [.. hosts.Select(static host => new ElementId(host))],
        };

    private static RoomHoleGridReach.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, Mm(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static RoomHoleGridReach.Axis PerpWall(double xMm, long hostId, double halfWidthMm) =>
        new(new XYZ(Mm(xMm), 0, 0), new XYZ(0, 1, 0), 10, Mm(halfWidthMm), hostId);

    private static List<long> Ids(DimLine line) => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw)];

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
