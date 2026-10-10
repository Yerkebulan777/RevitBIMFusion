using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

// Seam RoomMergePair: пара → ось или Why, без очередей склейки.
public sealed class RoomMergePairTests
{
    private const long Room = 10;

    [Fact]
    public void WallBetweenAboveMaxMmRejectsPair()
    {
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250);
        RoomHoleGridReach.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(1500), 0, 1);
        MergeFrame pair = MergeFrame.Of(first, second);

        (RoomLineCornerJoin.AxisSpan? axis, bool shifted, string why) = RoomMergePair.WallRuledAxis(
            pair, pair.SpanAt(pair.AxisPerp), [wall], NoOwn(), allowShift: true);

        Assert.Null(axis);
        Assert.False(shifted);
        Assert.Equal("wall-between 1", why);
    }

    [Fact]
    public void PreferredInsideUsesLoserAxisWhenNormalsOppose()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1);
        DimLine second = Segment(2, along0: 0, along1: 1000, yMm: -1000, normalY: -1);
        MergeFrame pair = MergeFrame.Of(first, second);
        DimLine loser = RoomMergePair.SmallCompare(first, second) > 0 ? first : second;

        RoomLineCornerJoin.AxisSpan preferred = RoomMergePair.PreferredInside(pair);

        Assert.Equal(loser.ShiftNormal.Y, preferred.ShiftNormal.Y, 6);
        double loserPosition = loser.ShiftNormal.Y * loser.PerpOffset;
        double preferredPosition = preferred.ShiftNormal.Y * preferred.PerpOffset;
        Assert.Equal(loserPosition, preferredPosition, 6);
    }

    private static ILookup<long, RoomHoleGridReach.Axis> NoOwn()
        => Array.Empty<RoomHoleGridReach.Axis>().ToLookup(static wall => wall.HostId);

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
