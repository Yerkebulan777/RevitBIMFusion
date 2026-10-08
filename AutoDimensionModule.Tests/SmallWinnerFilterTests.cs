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

    // Изопериметрическая площадь в кв. футах: 20 ≈ 1,86 м² (≤2,5), 43 ≈ 4 м² (2,5…5), 100 ≈ 9,29 м² (>5).
    private const double SmallIsoFtSq = 20;
    private const double MidIsoFtSq = 43;
    private const double BigIsoFtSq = 100;

    [Fact]
    public void OppositePairKeepsWinnerWithOnlyPerpendicularIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 1000);

        DimLine winner = Assert.Single(kept);
        Assert.Equal(WinnerTrace, winner.TraceId);
        Assert.Equal(Mm(-500), winner.PerpOffset, 1e-9);
        Assert.Equal([Room], winner.Rooms.Select(static room => room.Id.Value));
        Assert.Contains(PerpHost, Ids(winner));
        Assert.DoesNotContain(WinnerHost, Ids(winner));
        Assert.DoesNotContain(LoserHost, Ids(winner));
        Assert.Contains(DimLineJournal.Lines, static line => line.Contains("small-winner", StringComparison.Ordinal));
    }

    // 2,5…5 м²: победитель и середина как у малого, параллельные Id не снимаются.
    [Fact]
    public void MidAreaWinnerKeepsParallelIdsAtMiddle()
    {
        DimLine kept = Assert.Single(DropAt(MidIsoFtSq, winnerYMm: 1000));

        Assert.Equal(WinnerTrace, kept.TraceId);
        Assert.Equal(Mm(-500), kept.PerpOffset, 1e-9);
        Assert.False(kept.PerpendicularOnly);
        Assert.Contains(WinnerHost, Ids(kept));
        Assert.Contains(LoserHost, Ids(kept));
        Assert.Contains(PerpHost, Ids(kept));
    }

    // Своих перпендикулярных Id у победителя нет: стена, чья ось пересекает его отрезок, приходит из зоны дотягивания.
    [Fact]
    public void WinnerGetsCrossingPerpendicularWallInsteadOfEmptyIds()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 1000, winnerHosts: [WinnerHost], perpHalfWidthMm: 100);

        DimLine winner = Assert.Single(kept);
        Assert.Equal([PerpHost], Ids(winner));
        Assert.Equal("reach", winner.Adopted[PerpHost]);
    }

    // Attach после угла и пробы возвращает торец параллельной стены у проёма: победитель малого помещения его снимает.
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

    // WithFresh снимает параллельную стену, принятую после шага 07 (reach, склейка, победитель 12), до счёта.
    [Fact]
    public void WithFreshStripsParallelWallForPerpendicularOnlyLine()
    {
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1000));
        ILookup<long, RoomHoleGridReach.Axis> own = new[] { Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 100) }.ToLookup(static axis => axis.HostId);
        DimLine adopted = winner.WithAdopted([new ElementId(WinnerHost)], "reach");

        DimLine fresh = adopted.WithFresh(new View(), new DimensionReferenceCounter(), [], own);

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
        List<DimLine> kept = Drop(smallRoom: false, winnerYMm: 1000);

        Assert.Equal(2, kept.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, static line => line.Contains("small-winner", StringComparison.Ordinal));
    }

    // Нормаль сдвига не важна: параллельные с совпадающими концами — пара.
    [Fact]
    public void SameShiftNormalsStillPairs()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: -1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal(WinnerTrace, Assert.Single(SmallRoom(loser, winner)).TraceId);
    }

    // Порога поперёк нет: встречные линии вытянутого малого помещения (3120×875) — тоже пара.
    [Fact]
    public void FarPerpStillPairs()
    {
        DimLineJournal.Lines.Clear();
        DimLine winner = Assert.Single(Drop(smallRoom: true, winnerYMm: 1600));

        Assert.True(winner.PerpendicularOnly);
        Assert.DoesNotContain(WinnerHost, Ids(winner));
    }

    // Конец ровно на CollinearGapMm (1000 мм) от конца соседки: порог берётся, пара.
    [Fact]
    public void EndAtGapStillPairs()
    {
        DimLineJournal.Lines.Clear();
        Assert.Single(Drop(smallRoom: true, winnerYMm: 1000, winnerAlong1: 3000));
    }

    // Короткие линии рядом вдоль, без перекрытия (уступ): концы в пределах 1000 мм, но это разные пролёты, не пара.
    [Fact]
    public void SideBySideShortLinesKeepBoth()
    {
        DimLine left = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 875, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine right = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 900, along1: 1775, BoundaryWeight.Insulation, [WinnerHost], SmallIsoFtSq);

        Assert.Equal(2, SmallRoom(left, right).Count);
    }

    // Конец короче соседки больше чем на CollinearGapMm (1000 мм): линии разные, не пара.
    [Fact]
    public void UnequalLengthsKeepBoth()
    {
        DimLineJournal.Lines.Clear();
        List<DimLine> kept = Drop(smallRoom: true, winnerYMm: 1000, winnerAlong1: 2900);

        Assert.Equal(2, kept.Count);
        // Без пары — те же перпендикулярные стены: своя параллельная стена снята у обеих.
        Assert.All(kept, static line => Assert.True(line.PerpendicularOnly));
        Assert.DoesNotContain(LoserHost, kept.SelectMany(Ids));
        Assert.DoesNotContain(WinnerHost, kept.SelectMany(Ids));
    }

    // Одна линия в малом помещении: пары нет, параллельная стена всё равно снимается.
    [Fact]
    public void SingleLineDropsParallelWall()
    {
        DimLine line = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        DimLine kept = Assert.Single(SmallRoom(line));

        Assert.True(kept.PerpendicularOnly);
        Assert.Equal([PerpHost], Ids(kept));
    }

    // Направления линий встречные: рама проецирует концы в одном базисе, пара та же.
    [Fact]
    public void ReversedDirectionStillPairs()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: -4000, along1: 0, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq, directionX: -1);
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        Assert.Equal(WinnerTrace, Assert.Single(SmallRoom(loser, winner)).TraceId);
    }

    // Нормали сдвига спиной тоже пара: важна параллельность, не направление сдвига.
    [Fact]
    public void BackToBackStillPairs()
    {
        DimLine below = Line(LoserTrace, yMm: 0, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq);
        DimLine above = Line(WinnerTrace, yMm: 1000, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost], SmallIsoFtSq);

        Assert.Equal(WinnerTrace, Assert.Single(SmallRoom(below, above)).TraceId);
    }

    // Узкое помещение 875 мм: после сдвига 06 линии прошли друг за друга — всё равно пара (нормаль не важна).
    [Fact]
    public void CrossedAfterShiftPairsByChords()
    {
        DimLine below = Line(LoserTrace, yMm: 500, normalY: 1, along0: 500, along1: 3500, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq)
            with { Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(Mm(500), 0, 0), new XYZ(Mm(3500), 0, 0))] };
        DimLine above = Line(WinnerTrace, yMm: 375, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost], SmallIsoFtSq)
            with { Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(Mm(500), Mm(875), 0), new XYZ(Mm(3500), Mm(875), 0))] };

        Assert.Single(SmallRoom(below, above));
    }

    // Дуга тесселируется в непараллельные оси: как в Attach, Id остаётся; прямая параллельная стена снимается.
    [Fact]
    public void WithoutParallelWallsKeepsArcWall()
    {
        const long ArcHost = 5;
        DimLine line = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, ArcHost], SmallIsoFtSq)
            with { PerpendicularOnly = true };
        ILookup<long, RoomHoleGridReach.Axis> own = new[]
        {
            Wall(1000, WinnerHost),
            Wall(900, ArcHost),
            new RoomHoleGridReach.Axis(new XYZ(0, Mm(900), 0), new XYZ(1, 1, 0).Normalize(), 10, 0, ArcHost),
        }.ToLookup(static axis => axis.HostId);

        DimLine clean = line.WithoutParallelWalls(own);

        Assert.Equal([ArcHost], Ids(clean));
        Assert.Contains(WinnerHost, clean.StrippedIds);
    }

    // Снятые Id проигравшего (запасной размер) переходят к победителю.
    [Fact]
    public void WinnerTakesLoserStrippedIds()
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], SmallIsoFtSq)
            with { StrippedIds = [99] };
        DimLine winner = Line(WinnerTrace, yMm: 1000, normalY: -1, along0: 500, along1: 3500, BoundaryWeight.Insulation, [WinnerHost, PerpHost], SmallIsoFtSq);

        DimLine kept = Assert.Single(SmallRoom(loser, winner));

        Assert.Equal(WinnerTrace, kept.TraceId);
        Assert.Contains(99L, kept.StrippedIds);
    }

    private static List<DimLine> SmallRoom(params DimLine[] lines)
        => RoomBoundaryFilter.DropSmallOpposite(
            lines, new View(), new DimensionReferenceCounter(), new RoomBoundaryFilter.SmallRoomWalls([Wall(0, LoserHost), Wall(1000, WinnerHost), PerpWall(2000, PerpHost, 0)], []));

    // Короткая линия — утеплитель на y победителя, длинная — вспомогательная на y = 0.
    private static List<DimLine> Drop(bool smallRoom, double winnerYMm, long[]? winnerHosts = null, double perpHalfWidthMm = 0, double winnerAlong1 = 3500)
        => DropAt(smallRoom ? SmallIsoFtSq : BigIsoFtSq, winnerYMm, winnerHosts, perpHalfWidthMm, winnerAlong1);

    private static List<DimLine> DropAt(double isoFtSq, double winnerYMm, long[]? winnerHosts = null, double perpHalfWidthMm = 0, double winnerAlong1 = 3500)
    {
        DimLine loser = Line(LoserTrace, yMm: 0, normalY: 1, along0: 0, along1: 4000, BoundaryWeight.Auxiliary, [LoserHost], isoFtSq);
        DimLine winner = Line(WinnerTrace, yMm: winnerYMm, normalY: -1, along0: 500, along1: winnerAlong1, BoundaryWeight.Insulation, winnerHosts ?? [WinnerHost, PerpHost], isoFtSq);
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

    private static RoomHoleGridReach.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, Mm(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static RoomHoleGridReach.Axis PerpWall(double xMm, long hostId, double halfWidthMm) =>
        new(new XYZ(Mm(xMm), 0, 0), new XYZ(0, 1, 0), 10, Mm(halfWidthMm), hostId);

    private static List<long> Ids(DimLine line) => [.. line.BoundaryElementIds.Select(ElementIdHelper.GetRaw)];

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
