using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class RoomMergePairTests
{
    private const long Room = 10;

    [Fact]
    public void WallBetweenDoesNotRejectAxis()
    {
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(1500), 0, 1);
        MergeFrame pair = MergeFrame.Create(first, second);

        (RoomLineCornerJoin.AxisSpan? axis, bool shifted, string why) = RoomMergePair.ChooseWallConstrainedAxis(
            pair, pair.CreateSpanAtOffset(pair.AxisPerp), [wall], NoOwn(), allowShift: true);

        Assert.NotNull(axis);
        Assert.False(shifted);
        Assert.Equal(250, UnitManager.FootToWholeMm(axis.Value.PerpOffset));
        Assert.Empty(why);
        Assert.Null(RoomMergePair.GetPlanAxisRejectionReason(pair, pair.CreateSpanAtOffset(Mm(500)), [wall], NoOwn()));
    }

    [Fact]
    public void PreferredInsideUsesLoserAxisWhenNormalsOppose()
    {
        DimLine first = Segment(1, along0: 0, along1: 1000, yMm: 0, normalY: 1);
        DimLine second = Segment(2, along0: 0, along1: 1000, yMm: -1000, normalY: -1);
        MergeFrame pair = MergeFrame.Create(first, second);
        DimLine loser = RoomMergePair.CompareSmallRoomPriority(first, second) > 0 ? first : second;

        RoomLineCornerJoin.AxisSpan preferred = RoomMergePair.GetPreferredInsideAxis(pair);

        Assert.Equal(loser.ShiftNormal.Y, preferred.ShiftNormal.Y, 6);
        double loserPosition = loser.ShiftNormal.Y * loser.PerpOffset;
        double preferredPosition = preferred.ShiftNormal.Y * preferred.PerpOffset;
        Assert.Equal(loserPosition, preferredPosition, 6);
    }

    [Fact]
    public void DirectionBonusCanOvercomeHigherBaseScore()
    {
        DimLine up = Segment(1, 0, 3000, normalY: 1);
        DimLine down = Segment(2, 0, 3000, normalY: -1) with
        {
            Score = up.Score!.Value with { Gap = up.Score.Value.Gap + 1 },
        };

        Assert.True(RoomMergePair.CompareSmallRoomPriority(up, down) < 0);
    }
    [Fact]
    public void HigherBaseScoreCanOvercomeDirectionBonus()
    {
        DimLine up = Segment(1, 0, 3000, normalY: 1);
        DimLine down = Segment(2, 0, 3000, normalY: -1) with
        {
            Score = up.Score!.Value with { Gap = up.Score.Value.Gap + 3 },
        };

        Assert.True(RoomMergePair.CompareSmallRoomPriority(down, up) < 0);
    }
    [Fact]
    public void NearlyDiagonalOppositeNormalsDoNotChangeScore()
    {
        DimLine first = Segment(1, 0, 3000) with { ShiftNormal = new XYZ(0.70710678, 0.70710679, 0) };
        DimLine second = first with { ShiftNormal = new XYZ(-0.70710678, -0.70710679, 0) };

        Assert.Equal(first.Score!.Value.Total, RoomMergePair.SmallRoomScore(first));
        Assert.Equal(second.Score!.Value.Total, RoomMergePair.SmallRoomScore(second));
        Assert.Equal(0, DimLine.CompareShiftDirection(first, second));
    }

    [Fact]
    public void DirectionsWithSameBonusAreTied()
    {
        DimLine up = Segment(1, 0, 3000);
        DimLine diagonal = up with { ShiftNormal = new XYZ(-0.6, 0.8, 0) };

        Assert.Equal(0, DimLine.CompareShiftDirection(up, diagonal));
    }
    [Fact]
    public void ScoreTiePrefersShiftNormalUp()
    {
        DimLine down = Segment(1, 0, 3000, normalY: -1);
        DimLine up = Segment(2, 0, 3000, normalY: 1);

        Assert.True(RoomMergePair.CompareSmallRoomPriority(down, up) > 0);
        Assert.True(RoomMergePair.CompareSmallRoomPriority(up, down) < 0);
    }

    [Fact]
    public void ScoreTiePrefersShiftNormalLeft()
    {
        DimLine left = Segment(1, 0, 3000) with { Direction = XYZ.BasisY, ShiftNormal = new XYZ(-1, 0, 0) };
        DimLine right = left with { TraceId = 2, ShiftNormal = new XYZ(1, 0, 0) };

        Assert.True(RoomMergePair.CompareSmallRoomPriority(left, right) < 0);
        Assert.True(RoomMergePair.CompareSmallRoomPriority(right, left) > 0);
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
        DimLine downEarly = Segment(1, 0, 3000, normalY: -1);
        DimLine upLate = Segment(9, 0, 3000, normalY: 1);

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
            [new RoomRef(new ElementId(Room), 20, new XYZ(Mm(1000), Mm(500), 0))])
        {
            Weight = BoundaryWeight.Brickwork,
            TraceId = trace,
            OwnBoundaryElementIds = [new ElementId(trace)],
        }.WithScore([], 0);

    private static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);
}
