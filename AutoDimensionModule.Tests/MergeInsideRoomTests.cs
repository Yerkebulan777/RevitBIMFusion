using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Xunit.Collection("DimLineJournal")]
public sealed class MergeInsideRoomTests
{
    private const long Room = 10;

    // Склейка получает новый номер после уже выданных и помнит родителей: журнал называет их в строке «#1+#2→».
    [Fact]
    public void MergeTakesNextTraceIdAndRecordsParents()
    {
        var traceIds = new TraceIds();
        int first = traceIds.Next();
        int second = traceIds.Next();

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

    // Промежуточная склейка ни на один снимок не попадает: родословная через неё ведёт к исходным линиям.
    [Fact]
    public void ChainedMergeKeepsIntermediateParents()
    {
        var traceIds = new TraceIds();
        int first = traceIds.Next();
        int second = traceIds.Next();
        int third = traceIds.Next();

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
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 2100, along1: 3100)],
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
    [InlineData(1500, 1, true)]
    [InlineData(1501, 1, false)]
    [InlineData(3000, -1, true)]
    [InlineData(3001, -1, false)]
    public void OpposeHalfPerpMergesOpposingAtHalfAndSameShiftAtFull(double yMm, int sign, bool merges)
    {
        // sign 1 — вторая линия смотрит навстречу (встречные), -1 — в ту же сторону (попутные).
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, 0, 1000, 0), Segment(2, 0, 1000, yMm, normalY: -sign)],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true);

        Assert.Equal(merges, merged.Count == 1);
    }

    // Встречные: ось — проигравшего, y = 0 или 1000. Своя стена на 2600 мм дальше OwnWallMaxMm (1500) от любой из них, склейки нет.
    // yMm — смещение по нормали: вторая с normalY −1 и yMm −1000 стоит на y = +1000.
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

    // Встречные (07): ось склейки — ось проигравшего по счёту, с его нормалью. Середина (y = 500) здесь не нужна.
    // Оба порядка: рама (левая при равной длине) — то проигравший, то победитель.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void OpposingEndMergeKeepsLoserAxis(int firstTrace, int secondTrace)
    {
        DimLine first = Segment(firstTrace, along0: 0, along1: 1000, yMm: 0, normalY: 1);
        DimLine second = Segment(secondTrace, along0: 0, along1: 1000, yMm: -1000, normalY: -1);
        DimLine loser = RoomMergePair.SmallCompare(first, second) > 0 ? first : second;

        DimLine merged = Assert.Single(RoomLineMerger.MergeInsideRoom(
            [first, second],
            NoWalls(),
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true));

        double loserPosition = loser.ShiftNormal.Y * loser.PerpOffset;
        double mergedPosition = merged.ShiftNormal.Y * merged.PerpOffset;
        Assert.Equal(loser.ShiftNormal.Y, merged.ShiftNormal.Y, 6);
        Assert.Equal(loserPosition, mergedPosition, 6);
    }

    // Склеенная линия без счёта встречается со встречной: счёт склейки ставит score (как в ApplySmallRoom).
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

    // Коллинеарные в пределах 50 мм: ось не сдвигается, ближняя стена на 90 мм (пол 300) не мешает склейке.
    [Fact]
    public void CollinearWithinFiftyMmMergesDespiteNearWall()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 3, normalY: 1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        PlanWallAxes.Axis nearWall = new(new XYZ(0, Mm(90), 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.Merge([first, second], GapWallsOnly(nearWall));

        Assert.Single(merged);
    }

    // Линии в 160 и 260 мм от стены: прежний отступ ниже 300 мм разрешён, дальняя ось не требует сдвига.
    [Fact]
    public void NearWallPairShiftsAxisToFloor()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.Merge([first, second], GapWallsOnly(nearWall));

        DimLine line = Assert.Single(merged);
        Assert.Equal(260d, UnitManager.FootToWholeMm(line.PerpOffset));
    }

    // Склейка в помещение также сохраняет прежний отступ ниже 300 мм.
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

    // Шаг 07, встречные: новая линия берёт нормаль проигравшего (здесь вторая, по TraceId). Ось, которую дала стена, строится в нормали рамы,
    // и её надо перевернуть: иначе линия смотрит на победителя.
    [Fact]
    public void OpposedInsideRoomMergeKeepsLoserNormal()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: -260, normalY: -1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.MergeInsideRoom([first, second], GapWallsOnly(nearWall), 1000, 500, smallRoom: true);

        DimLine line = Assert.Single(merged);
        Assert.True(line.ShiftNormal.Y < 0);
        Assert.Equal(260d, UnitManager.FootToWholeMm(line.PerpOffset * line.ShiftNormal.Y));
    }

    // Стена между линиями не запрещает склейку внутри помещения; прижим по-прежнему проверяется.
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

    // Линия на 400 мм (между полом и 500) и линия на 160 мм: склейка идёт по оси линии на 400, а не сдвигается до 300.
    [Fact]
    public void PairWithLineInBandMergesOnItsAxis()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: -400, normalY: -1) with { ReferenceFaces = [new FaceKey(900, 0, 0, 0)] };
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.Merge([first, second], GapWallsOnly(nearWall));

        DimLine line = Assert.Single(merged);
        Assert.Equal(400d, UnitManager.FootToWholeMm(line.PerpOffset));
    }

    // Линия в полосе (300; 500) мм, которую стена вдоль не перекрывает, сдвиг не блокирует: сдвиг ставит ось на 300 мм по второй линии.
    [Fact]
    public void BandLineNotFacingWallDoesNotBlockShift()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 400, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 160, normalY: 1);
        PlanWallAxes.Axis wall = new(new XYZ(Mm(1000), 0, 0), new XYZ(1, 0, 0), Mm(1000), 0, 1);

        RoomLineCornerJoin.AxisSpan? shifted = RoomMergePair.ShiftFromWall(
            MergeFrame.Of(first, second), new PlanWallAxes.ParallelWallBlock(wall, Mm(160), 300), [wall], NoOwn()).Axis;

        Assert.True(shifted.HasValue);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Value.PerpOffset));
    }

    // Та же полоса, но стена вдоль перекрывает и линию в полосе: её ось уже проверена, сдвиг не даём.
    [Fact]
    public void BandLineFacingWallBlocksShift()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 400, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 160, normalY: 1);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(2000), 0, 1);

        Assert.False(RoomMergePair.ShiftFromWall(
            MergeFrame.Of(first, second), new PlanWallAxes.ParallelWallBlock(wall, Mm(160), 300), [wall], NoOwn()).Axis.HasValue);
    }

    // Встречные на y = 0, рама нормалью вниз. Простенок 1 м на y = +200, стена комнаты на +3000. Сторона сдвига — по минимуму:
    // вверх 200 < вниз ∞ — ось уходит вниз, на 300 мм от простенка (y = −100), а не перепрыгивает его вверх, как дало бы среднее (~1880 > 1500).
    [Fact]
    public void OpposingShiftSideUsesMinimumGapNotMean()
    {
        DimLine frame = Segment(1, along0: 0, along1: 6000, normalY: -1);
        DimLine item = Segment(2, along0: 1000, along1: 4000, normalY: 1);
        PlanWallAxes.Axis pier = new(new XYZ(Mm(2000), Mm(200), 0), new XYZ(1, 0, 0), Mm(1000), 0, 1);
        PlanWallAxes.Axis room = new(new XYZ(Mm(-1000), Mm(3000), 0), new XYZ(1, 0, 0), Mm(8000), 0, 2);

        RoomLineCornerJoin.AxisSpan? shifted = RoomMergePair.ShiftFromWall(
            MergeFrame.Of(frame, item), new PlanWallAxes.ParallelWallBlock(pier, Mm(200), 300), [pier, room], NoOwn()).Axis;

        Assert.True(shifted.HasValue);
        Assert.Equal(-1, shifted.Value.ShiftNormal.Y, 6);
        Assert.Equal(-100d, UnitManager.FootToWholeMm(shifted.Value.PerpOffset * shifted.Value.ShiftNormal.Y));
    }

    private static DimLineContext NoWalls() => new(new View(), new DimensionReferenceCounter(), [], [], new TraceIds());

    // Стены только зазора, как до DimLineContext: хост вне Id линий, правило своих стен их не видит.
    private static DimLineContext GapWallsOnly(params PlanWallAxes.Axis[] walls)
        => new(new View(), new DimensionReferenceCounter(), [], [.. walls.Select(static wall => wall with { HostId = wall.HostId + 1000 })], new TraceIds());

    private static ILookup<long, PlanWallAxes.Axis> NoOwn() => Array.Empty<PlanWallAxes.Axis>().ToLookup(static wall => wall.HostId);

    // Стена 0 — та, от которой ушли: сдвинутая ось на 300 мм от неё, на сторону линий. Параллельная стена с другой стороны стены 0 перекрывает пару вдоль:
    // ближе 500 мм к сдвинутой оси — сдвиг не проходит; ровно 500 мм — проходит.
    [Theory]
    [InlineData(-100, 2)]
    [InlineData(-199, 2)]
    [InlineData(-200, 1)]
    public void NearWallShiftNeedsFiveHundredFromFacingParallelWall(int otherWallMm, int expectedCount)
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis otherWall = new(new XYZ(0, Mm(otherWallMm), 0), new XYZ(1, 0, 0), 77, 0, 2);

        var shifted = RoomMergePair.ShiftFromWall(MergeFrame.Of(first, second),
            new(nearWall, Mm(160), 300), [nearWall, otherWall], NoOwn(), shiftSide: 1);
        Assert.Equal(expectedCount == 1, shifted.Axis is not null);
    }

    // Линии по разные стороны стены (y = 0): первая на +250 мм (0…3000), вторая на −250 мм (3000…4000), обе нормалями вверх.
    // Стена идёт вдоль первой линии на wallLengthMm. Пара может склеиться и со штрафом WallBetween = −1; ось отступает от стены до 300 мм.
    [Theory]
    [InlineData(500, 1)]
    [InlineData(1000, 1)]
    [InlineData(1500, 2)]
    [InlineData(3000, 2)]
    public void WallBetweenPairUsesScoreInsteadOfHardRejection(int wallLengthMm, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250, normalY: 1);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250, normalY: 1);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(wallLengthMm), 0, 1);

        DimLineJournal.Lines.Clear();
        List<DimLine> merged = RoomLineMerger.Merge([first, second], GapWallsOnly(wall));

        Assert.Equal(expectedCount, merged.Count);
        Assert.DoesNotContain(DimLineJournal.Lines, text => text.Contains("wall-between"));
        if (expectedCount == 2)
        {
            Assert.Contains(DimLineJournal.Lines, text => text.Contains("pair-score") && text.Contains(" + WallBetween=-1"));
        }
    }

    // Параллельная стена ближе 500 мм к сдвинутой оси, но пары вдоль не перекрывает (далеко по длине): сдвиг проходит, ось на 300 мм.
    [Fact]
    public void NearWallShiftIgnoresParallelWallNotFacingPair()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis farWall = new(new XYZ(Mm(5000), Mm(350), 0), new XYZ(1, 0, 0), 77, 0, 2);

        var shifted = RoomMergePair.ShiftFromWall(MergeFrame.Of(first, second),
            new(nearWall, Mm(160), 300), [nearWall, farWall], NoOwn(), shiftSide: 1);
        Assert.NotNull(shifted.Axis);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Axis.Value.PerpOffset));
    }

    // Вторая стена на той же линии (y = 0), что и отброшенная, перекрывает пару вдоль (от −500): это та же стена, от которой ушли,
    // и сдвиг она не запрещает. Без исключения по линии она бы стояла в 300 мм от оси и запретила сдвиг.
    [Fact]
    public void NearWallShiftIgnoresWallOnSameLine()
    {
        using var pairMin = new PairMinScoreScope();
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 160, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 260, normalY: 1);
        PlanWallAxes.Axis nearWall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 77, 0, 1);
        PlanWallAxes.Axis sameLine = new(new XYZ(Mm(-500), 0, 0), new XYZ(1, 0, 0), 77, 0, 2);

        var shifted = RoomMergePair.ShiftFromWall(MergeFrame.Of(first, second),
            new(nearWall, Mm(160), 300), [nearWall, sameLine], NoOwn(), shiftSide: 1);
        Assert.NotNull(shifted.Axis);
        Assert.Equal(300d, UnitManager.FootToWholeMm(shifted.Axis.Value.PerpOffset));
    }

    // Горизонтальная 0…900 и вторая линия, начинающаяся в offset мм от пересечения осей (1000, 0).
    // Близкие торцы при 30°, 45°, 90° и меньшем угле 60° для направления 120° сшиваются; зазор 430 мм и угол 15° не проходят.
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

    // Подрезка 850…1100 до пересечения оставила бы 150 мм — меньше минимума Brickwork (200 мм): пара не сшивается.
    [Fact]
    public void StitchCornersSkipsTrimBelowMinimumLength()
    {
        List<DimLine> lines = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 850, along1: 1100), Ray(2, 45, 212)]);

        Assert.Equal(Mm(1100), lines[0].AlongMax, 9);
    }

    // Торец горизонтальной в пределах порога у двух линий (45° — 292 мм, 135° — 158 мм): берёт первую по порядку, вторая остаётся.
    [Fact]
    public void StitchCornersStitchesEachEndOnce()
    {
        DimLine late = Ray(3, 135, 212);

        List<DimLine> lines = RoomLineCornerJoin.StitchCorners([Segment(1, along0: 0, along1: 900), Ray(2, 45, 212), late]);

        Assert.Equal(Mm(1000), lines[0].AlongMax, 9);
        Assert.Equal(Corner.DotProduct(lines[1].Direction), lines[1].AlongMin, 9);
        Assert.Equal(late.AlongMin, lines[2].AlongMin, 9);
    }

    // Угол сшивания от 0° пропускает параллельные: пересечения нет — линии без изменений, без бесконечной длины.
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
            Assert.StartsWith("05 DIM CornerJoin ", row);
            Assert.Contains("#1x#2 corner " + outcome, row);
            Assert.Contains("angle=" + angleDeg.ToString(System.Globalization.CultureInfo.InvariantCulture), row);
            Assert.Contains("limits=30..120deg/300mm", row);
            Assert.Contains("A dir=(1,0) ends=(0,0)..(900,0)", row);
            Assert.Contains("B dir=(", row);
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

    // Линия 1000 мм под углом angleDeg через Corner, начало — в offset мм от него.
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

    private static DimLine Segment(int trace, double along0, double along1, double yMm = 0, int normalY = 1)
        => new DimLine(
            new XYZ(1, 0, 0),
            new XYZ(0, normalY, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm),
            [new RoomRef(new ElementId(Room), 20, new XYZ(Mm(1000), Mm(500), 0))])
        {
            Weight = BoundaryWeight.Brickwork,
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(trace)],
        }.WithScore([], 0);

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
