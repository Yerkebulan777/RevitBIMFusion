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
    public void WallBetweenDoesNotRejectAxis()
    {
        DimLine first = Segment(1, along0: 0, along1: 3000, yMm: 250);
        DimLine second = Segment(2, along0: 3000, along1: 4000, yMm: -250);
        PlanWallAxes.Axis wall = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), Mm(1500), 0, 1);
        MergeFrame pair = MergeFrame.Of(first, second);

        (RoomLineCornerJoin.AxisSpan? axis, bool shifted, string why) = RoomMergePair.WallRuledAxis(
            pair, pair.SpanAt(pair.AxisPerp), [wall], NoOwn(), allowShift: true);

        Assert.NotNull(axis);
        Assert.False(shifted);
        Assert.Equal(250, UnitManager.FootToWholeMm(axis.Value.PerpOffset));
        Assert.Empty(why);
        Assert.Null(RoomMergePair.PlanAxisMiss(pair, pair.SpanAt(Mm(500)), [wall], NoOwn()));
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

    // Счёт и длина равны: выигрывает нормаль вверх (+Y), порядок TraceId не важен.
    [Fact]
    public void ScoreTiePrefersShiftNormalUp()
    {
        DimLine down = Segment(1, 0, 3000, normalY: -1);
        DimLine up = Segment(2, 0, 3000, normalY: 1);

        Assert.True(RoomMergePair.SmallCompare(down, up) > 0);
        Assert.True(RoomMergePair.SmallCompare(up, down) < 0);
    }

    [Fact]
    public void ScoreTiePrefersShiftNormalLeft()
    {
        DimLine left = Segment(1, 0, 3000) with { Direction = XYZ.BasisY, ShiftNormal = new XYZ(-1, 0, 0) };
        DimLine right = left with { TraceId = 2, ShiftNormal = new XYZ(1, 0, 0) };

        Assert.True(RoomMergePair.SmallCompare(left, right) < 0);
        Assert.True(RoomMergePair.SmallCompare(right, left) > 0);
    }

    // Нормали в одну сторону: направление ничего не решает, дальше длиннее, затем меньший TraceId.
    [Fact]
    public void SameNormalFallsBackToLengthThenTraceId()
    {
        DimLine longer = Segment(2, 0, 4000);
        DimLine shorter = Segment(1, 0, 3000);

        Assert.True(RoomMergePair.SmallCompare(shorter, longer) > 0);
        Assert.True(RoomMergePair.SmallCompare(Segment(1, 0, 3000), Segment(2, 0, 3000)) < 0);
    }

    // Общая развязка ничьей: нормаль вверх/влево сильнее TraceId; при одной стороне решает меньший TraceId.
    [Fact]
    public void TieBreakPrefersDirectionOverTraceId()
    {
        DimLine downEarly = Segment(1, 0, 3000, normalY: -1);
        DimLine upLate = Segment(9, 0, 3000, normalY: 1);

        Assert.True(DimLine.CompareTieBreak(downEarly, upLate) > 0);
        Assert.True(DimLine.CompareTieBreak(upLate, downEarly) < 0);
        Assert.True(DimLine.CompareTieBreak(Segment(1, 0, 3000), Segment(9, 0, 3000)) < 0);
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
