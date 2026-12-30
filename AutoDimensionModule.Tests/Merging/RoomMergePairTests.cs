using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using static AutoDimensionModule.Tests.TestUnits;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RoomMergePairTests
{
    private const long Room = 10;

    [Theory]
    [InlineData(1465, 29440, 110, 11070, 972, 1668)]
    [InlineData(-24000, 0, -16000, -8000, 2500, 2500)]
    [InlineData(0, 21000, 14000, 22000, 0, 500)]
    [InlineData(0, 21000, -7000, 1000, 0, 6500)]
    [InlineData(0, 26000, 20000, 28000, 0, 2333)]
    [InlineData(0, 18000, 0, 8000, 1200, 1300)]
    [InlineData(0, 24000, 16000, 24000, 0, 0)]
    [InlineData(0, 24000, 26000, 34000, 0, 10000)]
    [InlineData(0, 9000, 0, 8000, 1200, 1300)]
    public void PairCenterUsesNearestPartInEitherOrder(int start, int end, int from, int to, int offset, int distance)
    {
        DimLine first = Segment(1, start, end);
        DimLine second = Segment(2, from, to, offset);
        double expected = DimPairScore.CenterShare(distance);
        Assert.Equal(expected, MergePairFactors.Of(first, second).Center);
        Assert.Equal(expected, MergePairFactors.Of(second, first).Center);
    }


    [Fact]
    public void WallBetweenDoesNotRejectAxis()
    {
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(1500), 0, 1);
        MergeFrame pair = MergeFrame.Create(first, second);

        (RoomLineCornerJoin.AxisSpan? axis, bool shifted, string why) = RoomMergePair.ChooseWallConstrainedAxis(
            pair, pair.CreateSpanAtOffset(pair.AxisPerp), [wall]);

        Assert.NotNull(axis);
        Assert.False(shifted);
        Assert.Equal(250, UnitManager.FootToWholeMm(axis.Value.PerpOffset));
        Assert.Empty(why);
        Assert.Null(RoomMergePair.GetAxisRejectionReason(pair, pair.CreateSpanAtOffset(Mm(500)), [wall], NoOwn()));
    }

    [Fact]
    public void ProvisionalAxisDefersOnlyWhenMissingDensityCanReversePriority()
    {
        DimLine first = Segment(1, 0, 3000).WithScore([], 0);
        DimLine second = Segment(2, 0, 3000).WithScore([0, 1500], 0);
        Assert.Equal(0, RoomMergePair.CompareSmallRoomPriority(first, second));
        Assert.Equal(0, RoomMergePair.CompareSmallRoomPriority(second, first));
        DimLine clear = second with { Score = second.Score!.Value with { Mass = 0.1 } };
        Assert.True(RoomMergePair.CompareSmallRoomPriority(first, clear) > 0);
        Assert.True(RoomMergePair.CompareSmallRoomPriority(clear, first) < 0);
        DimLine dense = first.WithScore([0, 50], 0);
        Assert.True(RoomMergePair.CompareSmallRoomPriority(dense, second) > 0);
        Assert.True(RoomMergePair.CompareSmallRoomPriority(second, dense) < 0);
    }

    [Fact]
    public void NormalTowardCenterOnlyDecidesWithinScoreTolerance()
    {
        DimLine inward = Segment(1, 0, 3000, normalY: -1) with { BuildingCenter = new XYZ(0, -2, 0) };
        DimLine outward = Segment(2, 0, 3000, normalY: 1) with { BuildingCenter = inward.BuildingCenter };

        Assert.True(RoomMergePair.CompareSmallRoomPriority(inward, outward) < 0);
        Assert.True(RoomMergePair.CompareSmallRoomPriority(inward, outward with
        {
            Score = inward.Score!.Value with { Gap = inward.Score.Value.Gap + 0.03 },
        }) > 0);
    }

    [Fact]
    public void CenterOnAxisLeavesOppositeNormalsTied()
    {
        DimLine first = Segment(1, 0, 3000) with { BuildingCenter = XYZ.Zero };
        DimLine second = first with { ShiftNormal = first.ShiftNormal.Negate() };

        Assert.Equal(0, DimLine.CompareShiftDirection(first, second));
    }

    [Fact]
    public void SameNormalAndScoreKeepBothRegardlessOfLengthAndTraceId()
    {
        DimLine longer = Segment(2, 0, 4000);
        DimLine shorter = Segment(1, 0, 3000);

        Assert.Equal(0, RoomMergePair.CompareSmallRoomPriority(shorter, longer));
        Assert.Equal(0, RoomMergePair.CompareSmallRoomPriority(Segment(1, 0, 3000), Segment(2, 0, 3000)));
    }

    [Fact]
    public void TieBreakPrefersDirectionOverTraceId()
    {
        DimLine downEarly = Segment(1, 0, 3000, normalY: -1) with { BuildingCenter = new XYZ(0, 2, 0) };
        DimLine upLate = Segment(9, 0, 3000, normalY: 1) with { BuildingCenter = downEarly.BuildingCenter };

        Assert.True(DimLine.CompareShiftDirection(downEarly, upLate) > 0);
        Assert.True(DimLine.CompareShiftDirection(upLate, downEarly) < 0);
        Assert.Equal(0, DimLine.CompareShiftDirection(Segment(1, 0, 3000), Segment(9, 0, 3000)));
    }

    private static ILookup<long, PlanWallAxes.Axis> NoOwn()
        => Array.Empty<PlanWallAxes.Axis>().ToLookup(static wall => wall.HostId);

    private static DimLine Segment(int trace, double along0, double along1, double yMm = 0, int normalY = 1)
        => new DimLine(
            new XYZ(1, 0, 0),
            new XYZ(0, normalY, 0),
            Mm(along0),
            Mm(along1),
            Mm(yMm),
            [new RoomRef(new ElementId(Room), 20)])
        {
            Weight = BoundaryWeight.Brickwork,
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(trace)],
        }.WithScore([], 0);
}
