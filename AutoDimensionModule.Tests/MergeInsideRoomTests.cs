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

    // Встречные: ось — середина, 500 мм. Своя стена на 2600 мм — дальше OwnWallMaxMm (1500), склейки нет.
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

    private static DimLine Segment(int trace, double along0, double along1, double yMm = 0, int normalY = 1)
        => new(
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
        };

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
