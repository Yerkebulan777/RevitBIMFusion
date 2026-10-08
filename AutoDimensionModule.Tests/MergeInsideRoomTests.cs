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
            alongGapMm: DimensionThresholds.CollinearGapMm);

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
            alongGapMm: DimensionThresholds.CollinearGapMm);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void DefaultAlongLikeRoomMergeDoesNotMergeGap700Mm()
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            [Segment(1, along0: 0, along1: 1000), Segment(2, along0: 1700, along1: 2700)],
            walls: []);

        Assert.Equal(2, merged.Count);
    }

    private static DimLine Segment(int trace, double along0, double along1)
        => new(
            new XYZ(1, 0, 0),
            new XYZ(0, 1, 0),
            Mm(along0),
            Mm(along1),
            Mm(0),
            [new RoomRef(new ElementId(Room), 20, new XYZ(Mm(1000), Mm(500), 0))])
        {
            Weight = BoundaryWeight.Brickwork,
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(trace)],
        };

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
