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

    [Fact]
    public void CollinearGap700MmMergesWhenAlongIsCollinearGap()
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 1700, along1: 2700)],
            walls: [],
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
            walls: [],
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
            walls: [],
            roomMergeMm,
            roomMergeMm);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void SmallRoomPerp2000MmMergesWithSmallRoomThreshold()
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000, yMm: 0), Segment(2, along0: 0, along1: 1000, yMm: 2000)],
            walls: [],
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
            walls: [],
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
            walls: [],
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            opposeHalfPerp: true);

        Assert.Equal(merges, merged.Count == 1);
    }

    // Встречные: ось — проигравшего, y = 0 или 1000. Своя стена на 2600 мм дальше OwnWallMaxMm (1500) от любой из них, склейки нет.
    // yMm — смещение по нормали: вторая с normalY −1 и yMm −1000 стоит на y = +1000.
    [Fact]
    public void FarOwnWallBlocksSmallRoomEndMerge()
    {
        RoomHoleGridReach.Axis ownWall = new(new XYZ(0, Mm(2600), 0), new XYZ(1, 0, 0), 10, 0, 1);
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1), Segment(2, along0: 0, along1: 1000, yMm: -1000, normalY: -1)],
            walls: [],
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            opposeHalfPerp: true,
            own: new[] { ownWall }.ToLookup(static wall => wall.HostId));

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
        DimLine loser = RoomLineMerger.SmallCompare(first, second) > 0 ? first : second;

        DimLine merged = Assert.Single(RoomLineMerger.MergeInsideRoom(
            [first, second],
            walls: [],
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            opposeHalfPerp: true));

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
            walls: [],
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            opposeHalfPerp: true,
            score: static line => line.WithScore([]));

        Assert.Single(merged);
    }

    // Коллинеарные в пределах 50 мм: ось не сдвигается, ближняя стена на 90 мм (пол 300) не мешает склейке.
    [Fact]
    public void CollinearWithinFiftyMmMergesDespiteNearWall()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1);
        DimLine second = Segment(2, along0: 1000, along1: 2000, yMm: 3, normalY: 1);
        RoomHoleGridReach.Axis nearWall = new(new XYZ(0, Mm(90), 0), new XYZ(1, 0, 0), 77, 0, 1);

        List<DimLine> merged = RoomLineMerger.MergeLong([first, second], [nearWall], [], new DimensionReferenceCounter());

        Assert.Single(merged);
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
        }.WithScore([]);

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
