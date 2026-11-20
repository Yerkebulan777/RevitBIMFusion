using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public class PlanWallAxesTests
{
    private static RoomLineCornerJoin.AxisSpan Line(double alongMin = 0, double alongMax = 10, double perpOffset = 0) =>
        new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), alongMin, alongMax, perpOffset);

    private static PlanWallAxes.Axis VerticalAxis(
        double x, double halfWidth = 0, double y = -20, double length = 40, long hostId = 0) =>
        new(new XYZ(x, y, 0), new XYZ(0, 1, 0), length, halfWidth, hostId);

    [Fact]
    public void AxisHitKeepsNearerWall()
    {
        PlanWallAxes.AxisHit? hit = PlanWallAxes.FindNearestAxisAlongRay(
            Line(),
            5,
            new XYZ(0, 1, 0),
            [HorizontalWall(10), HorizontalWall(4)],
            minHalfWidth: null,
            padEnds: false);

        Assert.Equal(4.0, hit.GetValueOrDefault().Distance, 6);
    }

    [Fact]
    public void AxisGapMmIgnoresWallBehindAxis()
    {
        int gapMm = PlanWallAxes.MeasureMeanAxisGapMm(Line(perpOffset: 3), [HorizontalWall(2), HorizontalWall(6)]);

        Assert.Equal(914, gapMm);
    }

    [Fact]
    public void AxisGapMmAveragesInteriorProbes()
    {
        double lengthFt = UnitManager.MmToFoot(2500);
        double joint = lengthFt * 2.0 / 3.0;
        PlanWallAxes.Axis far = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), lengthFt + 2, 0);
        PlanWallAxes.Axis atJoint = new(new XYZ(joint - 0.15, 2, 0), new XYZ(1, 0, 0), 0.3, 0);
        PlanWallAxes.Axis atFixedStep = new(new XYZ(UnitManager.MmToFoot(1000) - 0.05, 1, 0), new XYZ(1, 0, 0), 0.1, 0);

        int gapMm = PlanWallAxes.MeasureMeanAxisGapMm(Line(alongMax: lengthFt), [far, atJoint, atFixedStep]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmIgnoresNoiseBetweenProbes()
    {
        PlanWallAxes.Axis atStart = new(new XYZ(-0.2, 1, 0), new XYZ(1, 0, 0), 0.5, 0);

        int gapMm = PlanWallAxes.MeasureMeanAxisGapMm(Line(), [atStart, HorizontalWall(6)]);

        Assert.Equal(1829, gapMm);
    }

    [Fact]
    public void AxisGapMmOnShortLineAveragesProbes()
    {
        PlanWallAxes.Axis atMiddle = new(new XYZ(-1, 6, 0), new XYZ(1, 0, 0), 5, 0);
        PlanWallAxes.Axis atStep = new(new XYZ(4.5, 2, 0), new XYZ(1, 0, 0), 2, 0);

        int gapMm = PlanWallAxes.MeasureMeanAxisGapMm(Line(alongMax: 6), [atMiddle, atStep]);

        Assert.Equal(1422, gapMm);
    }

    [Fact]
    public void AxisGapMmIsMaxWhenNoWall()
    {
        int gapMm = PlanWallAxes.MeasureMeanAxisGapMm(Line(), []);

        Assert.Equal(int.MaxValue, gapMm);
    }

    [Fact]
    public void AxisGapIgnoresWallThickness()
    {
        int gapMm = PlanWallAxes.MeasureMeanAxisGapMm(Line(), [HorizontalWall(2, halfWidth: 0.5), HorizontalWall(-4, halfWidth: 0.5)]);

        Assert.Equal(610, gapMm);
    }

    [Theory]
    [InlineData(2, 6819)]
    [InlineData(6, 6819)]
    [InlineData(12, int.MaxValue)]
    public void AxisGapSamplesShortLinesAtPieceCenters(double lengthFt, int expected)
    {
        PlanWallAxes.Axis pier = new(new XYZ(lengthFt / 2 - 0.1, 1.5, 0), new XYZ(1, 0, 0), 0.2, 0.5);

        Assert.Equal(expected, PlanWallAxes.MeasureMeanAxisGapMm(Line(alongMax: lengthFt), [pier]));
    }

    [Fact]
    public void AxisGapCatchesOffCenterPierOnShortLine()
    {
        double lengthFt = UnitManager.MmToFoot(500);
        PlanWallAxes.Axis edgePier = new(
            new XYZ(UnitManager.MmToFoot(350), UnitManager.MmToFoot(500), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(150),
            0.5);

        Assert.Equal(6833, PlanWallAxes.MeasureMeanAxisGapMm(Line(alongMax: lengthFt), [edgePier]));
    }

    [Fact]
    public void OwnParallelWallHoldsNewAxisWithinTheLimit()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis wall = HorizontalWall(0);
        XYZ normal = Line().ShiftNormal;

        Assert.Null(PlanWallAxes.FindOwnWallBeyondLimit([wall], normal, UnitManager.MmToFoot(limit), limit));
        Assert.Null(PlanWallAxes.FindOwnWallBeyondLimit([wall], normal, -UnitManager.MmToFoot(limit), limit));
        Assert.Equal(wall, PlanWallAxes.FindOwnWallBeyondLimit([wall], normal, UnitManager.MmToFoot(limit + 1), limit)?.Wall);
    }

    [Fact]
    public void EveryOwnParallelWallHolds()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis near = HorizontalWall(0);
        PlanWallAxes.Axis opposite = HorizontalWall(UnitManager.MmToFoot(limit + 500));

        Assert.Equal(opposite, PlanWallAxes.FindOwnWallBeyondLimit([near, opposite], Line().ShiftNormal, 0, limit)?.Wall);
    }

    [Fact]
    public void PerpendicularOwnWallHoldsWhenBeyondLimit()
    {
        PlanWallAxes.Axis end = VerticalAxis(x: 1000);

        Assert.NotNull(PlanWallAxes.FindOwnWallBeyondLimit([end], Line().ShiftNormal, 500, DimensionThresholds.OwnWallMaxMm));
        Assert.Null(PlanWallAxes.FindOwnWallBeyondLimit([end], Line().ShiftNormal, 0, DimensionThresholds.OwnWallMaxMm));
        Assert.Null(PlanWallAxes.FindOwnWallBeyondLimit([], Line().ShiftNormal, 500, DimensionThresholds.OwnWallMaxMm));
    }

    [Fact]
    public void PerpShiftPastParallelWallAxisIsForbidden()
    {
        RoomLineCornerJoin.AxisSpan line = Line();
        PlanWallAxes.Axis wall = HorizontalWall(0);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMaxMm);
        double? found = PlanWallAxes.FindNearestParallelAxisOffset(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(PlanWallAxes.IsWithinWallAxisLimit(Math.Abs(limit - axis)));
        Assert.False(PlanWallAxes.IsWithinWallAxisLimit(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void ShiftIsFreeWhenParallelWallDoesNotOverlap()
    {
        PlanWallAxes.Axis far = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        Assert.Null(PlanWallAxes.FindNearestParallelAxisOffset(Line(), [far]));
    }

    [Fact]
    public void NegativeDirectionStillUsesWallAxis()
    {
        var line = new RoomLineCornerJoin.AxisSpan(new XYZ(-1, 0, 0), new XYZ(0, -1, 0), 0, 10, 0);
        PlanWallAxes.Axis wall = new(new XYZ(-20, 0, 0), new XYZ(1, 0, 0), 40, 0.1);
        double limit = UnitManager.MmToFoot(DimensionThresholds.ParallelWallAxisMaxMm);
        double? found = PlanWallAxes.FindNearestParallelAxisOffset(line, [wall]);
        Assert.NotNull(found);
        double axis = found.Value;

        Assert.True(PlanWallAxes.IsWithinWallAxisLimit(Math.Abs(limit - axis)));
        Assert.False(PlanWallAxes.IsWithinWallAxisLimit(Math.Abs(limit + UnitManager.MmToFoot(1) - axis)));
    }

    [Fact]
    public void CloserWallWithoutOverlapLosesToFartherOverlap()
    {
        PlanWallAxes.Axis beside = new(new XYZ(100, 0, 0), new XYZ(1, 0, 0), 10, 0.1);
        PlanWallAxes.Axis under = new(new XYZ(-10, 5, 0), new XYZ(1, 0, 0), 40, 0.1);
        Assert.Equal(5, PlanWallAxes.FindNearestParallelAxisOffset(Line(), [beside, under]));
    }

    // The wall axis is at 1000 mm; both parents stand 1000 mm from it, so only the ahead/behind limit decides.
    // Shift normal +Y (sign 1): the wall is ahead of an axis below it (500 mm limit) and behind an axis above it (250 mm limit).
    [Theory]
    [InlineData(501, 1, true)] // 499 mm before the wall, ahead
    [InlineData(500, 1, false)] // exactly 500 mm before it passes
    [InlineData(1249, 1, true)] // 249 mm past the wall, behind
    [InlineData(1250, 1, false)] // exactly 250 mm past it passes
    [InlineData(1250, -1, true)] // the shift normal reversed: the wall is now ahead, 250 < 500
    public void WallAheadKeepsFiveHundredAndWallBehindKeepsTwoHundredFifty(int axisPerpMm, int normalSign, bool blocked)
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, axisPerpMm), Span(0, 3000, 0), Span(0, 3000, 0), [ParallelWall(1000)], 500, 250, normalSign);

        Assert.Equal(blocked, block is not null);
    }

    [Fact]
    public void MovingAwayIsAllowedEvenInsideTheLimit()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 400), Span(0, 3000, 200), Span(0, 3000, 400), [ParallelWall(0)], 500));
    }

    [Fact]
    public void MovingCloserThanPairPriorIsBlockedEvenInsideTheLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 100), Span(0, 3000, 200), Span(0, 3000, 200), [ParallelWall(0)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(200, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void PartnerAlreadyAtNewGapAllowsMovedLineInsideTheLimit()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 0), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(-300)], 500));
    }

    [Fact]
    public void PartnerAlreadyCloserDoesNotAllowCloserThanThatGap()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, -100), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(-300)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(300, block?.BoundMm);
        Assert.Equal(200, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void PartnerOnWallAxisDoesNotZeroTheLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 0), [LongParallelWall(0)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
        Assert.Equal(100, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(150, false)]
    [InlineData(99, true)]
    [InlineData(-100, true)]
    public void ExistingGapBelowFloorCanBePreservedButNotReduced(int target, bool blocked)
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, target), Span(0, 3000, 600), Span(3000, 5000, 100), [LongParallelWall(0)], 300);
        Assert.Equal(blocked, block is not null);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(500)]
    public void AxisClearanceDoesNotSubtractWallHalfWidth(int halfWidthMm)
    {
        PlanWallAxes.Axis wall = LongParallelWall(0) with { HalfWidth = UnitManager.MmToFoot(halfWidthMm) };
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 350), Span(0, 3000, 350), Span(3000, 5000, 450), [wall], 500));
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 250), Span(0, 3000, 350), Span(3000, 5000, 450), [wall], 500);
        Assert.Equal(250, UnitManager.FootToWholeMm(block!.Value.Gap));
        Assert.Equal(350, block.Value.BoundMm);
    }

    [Fact]
    public void HardFloorAllowsExactlyTheFloor()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 300), Span(0, 3000, 600), Span(3000, 5000, 300), [LongParallelWall(0)], 300));
    }

    [Fact]
    public void HardFloorIgnoresWallWithoutOverlap()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 600), Span(3000, 5000, 100), [Wall(100000, 2000, 0)], 300));
    }

    [Fact]
    public void MovingAwayBelowFloorIsAllowed()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 150), Span(0, 3000, 100), Span(3000, 5000, 150), [LongParallelWall(0)], 300));
    }

    [Fact]
    public void LimitSetsBothApproachAndCrossingBound()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 600), Span(0, 3000, 900), Span(0, 3000, 600), [ParallelWall(0)], 700));
        Assert.Equal(700, PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 600), Span(0, 3000, 900), Span(0, 3000, 800), [ParallelWall(0)], 700)?.BoundMm);
        Assert.Equal(700, PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, -600), Span(0, 3000, 200), Span(0, 3000, -600), [ParallelWall(0)], 700)?.BoundMm);
    }

    [Fact]
    public void HardFloorIsNotCheckedWhenNothingMoves()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 100), Span(0, 3000, 100), Span(3000, 5000, 100), [LongParallelWall(0)], 300));
    }

    [Fact]
    public void WallLongerThanLineStillBlocks()
    {
        var wall = new PlanWallAxes.Axis(
            new XYZ(UnitManager.MmToFoot(-5000), UnitManager.MmToFoot(-300), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(13000), 0, 9);

        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 0), Span(0, 3000, 600), Span(0, 3000, 600), [wall], 500);

        Assert.Equal(9, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    [Fact]
    public void SameShiftMergeAxisIsTheFartherLine()
    {
        DimLine far = ShiftLine(XYZ.BasisY, 600, 5);
        DimLine near = ShiftLine(XYZ.BasisY, 0, 20);
        MergeFrame pair = MergeFrame.Create(near, far);

        Assert.Equal(pair.ItemPerpOffset, pair.AxisPerp);
        Assert.NotEqual(pair.Frame.PerpOffset, pair.AxisPerp);
    }

    [Fact]
    public void OpposingShiftMergeAxisIsTheMiddle()
    {
        MergeFrame pair = MergeFrame.Create(ShiftLine(XYZ.BasisY, 0), ShiftLine(XYZ.BasisY.Negate(), 600));

        Assert.Equal(pair.MidPerpOffset, pair.AxisPerp);
    }

    [Theory]
    [InlineData(6, 1829)]
    [InlineData(30, 9144)]
    public void AxisMeanGapMmUsesSameProbesAsFaceGap(double farWallFt, int expectedMean)
    {
        PlanWallAxes.Axis pier = new(new XYZ(2.8, 1, 0), new XYZ(1, 0, 0), 1, 0);

        Assert.Equal(expectedMean, PlanWallAxes.MeasureMeanAxisGapMm(Line(), [HorizontalWall(farWallFt), pier]));
        Assert.Equal(int.MaxValue, PlanWallAxes.MeasureMeanAxisGapMm(Line(), []));
    }

    private static DimLine ShiftLine(XYZ normal, double perpMm, double lengthFt = 10) =>
        new(XYZ.BasisX, normal, 0, lengthFt, UnitManager.MmToFoot(perpMm), []);

    [Fact]
    public void CrossingWallAxisTakesFullLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, -400), Span(0, 3000, 200), Span(0, 3000, -400), [ParallelWall(0)], 500);

        Assert.Equal(500, block?.BoundMm);
        Assert.Equal(400, UnitManager.FootToWholeMm(block!.Value.Gap));
    }

    [Fact]
    public void UnmovedLineAndWallBesideMovedLineDoNotBlock()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 5000, 0), Span(0, 2500, 0), Span(2600, 5000, 300), [ParallelWall(40)], 500));
    }

    [Fact]
    public void WallAtLimitIsAllowed()
    {
        Assert.Null(PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 0), Span(0, 3000, 600), Span(0, 3000, 0), [ParallelWall(-500)], 500));
    }

    [Fact]
    public void WallOutsideTheOldBandStillBlocksInsideTheLimit()
    {
        PlanWallAxes.ParallelWallBlock? block = PlanWallAxes.FindBlockingParallelWall(
            Span(0, 3000, 400), Span(0, 3000, 0), Span(0, 3000, 100), [ParallelWall(800)], 500);

        Assert.Equal(7, block?.Wall.HostId);
        Assert.Equal(500, block?.BoundMm);
    }

    [Fact]
    public void WallBetweenAxisAndMovedLineCountsOneFullWallAsZero()
    {
        Assert.Equal(0, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [LongParallelWall(600)]), 9);
    }

    [Fact]
    public void WallBetweenIgnoresWallBesideOrPartialOrUnmovedLine()
    {
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(-300)]));
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(2600, 5000, 1200), [ParallelWall(600)]));
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 0), [ParallelWall(0)]));
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 1500, 600)]));
    }

    [Fact]
    public void WallBetweenIsStrict()
    {
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(0)]));
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(1200)]));
    }

    [Fact]
    public void WallBetweenShareIsOneWithoutAnyWallBetween()
    {
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), []));
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [ParallelWall(-300)]));
    }

    [Fact]
    public void WallBetweenReportsIdsAndCountOfFullSeparatingWalls()
    {
        PlanWallAxes.WallCoverage one = PlanWallAxes.MeasureWallsBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 3000, 600)]);

        Assert.Equal(0, one.Score, 9);
        Assert.Equal(1, one.Count);
        Assert.Equal([7L], one.Ids);
        Assert.Equal("ids 7, count 1", one.Describe());

        PlanWallAxes.WallCoverage two = PlanWallAxes.MeasureWallsBetween(
            Span(0, 3000, 0),
            Span(0, 3000, 1200),
            [Wall(0, 3000, 400), Wall(-500, 4000, 800) with { HostId = 8 }]);

        Assert.Equal(-1, two.Score, 9);
        Assert.Equal(2, two.Count);
        Assert.Equal([7L, 8L], two.Ids);
    }

    [Fact]
    public void WallBetweenWithoutFullSeparationHasNoIdsAndZeroCount()
    {
        PlanWallAxes.WallCoverage outside = PlanWallAxes.MeasureWallsBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(5000, 600, 600)]);
        Assert.Equal(1, outside.Score);
        Assert.Empty(outside.Ids);
        Assert.Equal(0, outside.Count);

        PlanWallAxes.WallCoverage partial = PlanWallAxes.MeasureWallsBetween(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, 2900, 600)]);
        Assert.Equal(1, partial.Score);
        Assert.Empty(partial.Ids);
        Assert.Equal(0, partial.Count);
    }

    [Fact]
    public void WallBetweenClampsCountAtTwoWalls()
    {
        PlanWallAxes.WallCoverage three = PlanWallAxes.MeasureWallsBetween(
            Span(0, 3000, 0),
            Span(0, 3000, 1200),
            [Wall(0, 3000, 300), Wall(0, 3000, 600) with { HostId = 8 }, Wall(0, 3000, 900) with { HostId = 9 }]);

        Assert.Equal(-1, three.Score);
        Assert.Equal(3, three.Count);
    }

    [Fact]
    public void WallBetweenSupportsPerpendicularAndDiagonalWalls()
    {
        // Два коллинеарных (или со сдвигом) отрезка x=[0..2000], y=0 и x=[3000..5000], y=500.
        RoomLineCornerJoin.AxisSpan left = Span(0, 2000, 0);
        RoomLineCornerJoin.AxisSpan right = Span(3000, 5000, 500);
        PlanWallAxes.Axis perpendicular = new(new XYZ(UnitManager.MmToFoot(2500), UnitManager.MmToFoot(-100), 0), XYZ.BasisY, UnitManager.MmToFoot(700), 0, 10);
        PlanWallAxes.Axis diagonal = new(new XYZ(UnitManager.MmToFoot(2200), UnitManager.MmToFoot(-200), 0), new XYZ(0.6, 0.8, 0), UnitManager.MmToFoot(1200), 0, 11);

        Assert.Equal(0, PlanWallAxes.CalculateWallSeparationScore(left, right, [perpendicular]), 9);
        Assert.Equal(0, PlanWallAxes.CalculateWallSeparationScore(left, right, [diagonal]), 9);
        Assert.Equal(-1, PlanWallAxes.CalculateWallSeparationScore(left, right, [perpendicular, diagonal]), 9);

        // Короткая перпендикулярная стена, не доходящая до y=500, не перекрывает полностью.
        PlanWallAxes.Axis shortPerp = new(new XYZ(UnitManager.MmToFoot(2500), 0, 0), XYZ.BasisY, UnitManager.MmToFoot(300), 0, 12);
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(left, right, [shortPerp]), 9);
    }

    [Fact]
    public void WallBetweenUnionsCollinearWallSegmentsOnSameAxis()
    {
        PlanWallAxes.Axis[] split =
        [
            Wall(0, 1500, 600) with { HostId = 10 },
            Wall(1500, 1500, 600) with { HostId = 11 },
        ];
        PlanWallAxes.WallCoverage joined = PlanWallAxes.MeasureWallsBetween(Span(0, 3000, 0), Span(0, 3000, 1200), split);
        Assert.Equal(0, joined.Score, 9);
        Assert.Equal(1, joined.Count);

        // Разрыв 100 мм не перекрывает линии целиком.
        PlanWallAxes.Axis[] gapped =
        [
            Wall(0, 1400, 600) with { HostId = 10 },
            Wall(1500, 1500, 600) with { HostId = 11 },
        ];
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), gapped), 9);
    }

    [Fact]
    public void WallBetweenDoesNotDependOnArgumentOrder()
    {
        RoomLineCornerJoin.AxisSpan first = Span(0, 2000, 0);
        RoomLineCornerJoin.AxisSpan second = Span(1000, 4000, 1200);
        PlanWallAxes.Axis[] walls = [Wall(500, 2500, 600)];

        Assert.Equal(0, PlanWallAxes.CalculateWallSeparationScore(first, second, walls), 9);
        Assert.Equal(0, PlanWallAxes.CalculateWallSeparationScore(second, first, walls), 9);
    }

    [Fact]
    public void WallBetweenShareIgnoresParallelWallBeyondLineEnds() =>
        Assert.Equal(1, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(5000, 600, 600)]));

    [Theory]
    [InlineData(600, 1)]
    [InlineData(1500, 1)]
    [InlineData(3000, 0)]
    public void WallBetweenRequiresFullCoverage(double wallLengthMm, double expected) =>
        Assert.Equal(expected, PlanWallAxes.CalculateWallSeparationScore(Span(0, 3000, 0), Span(0, 3000, 1200), [Wall(0, wallLengthMm, 600)]), 9);

    [Fact]
    public void FindOwnWallBeyondLimitPerpendicularWallCrossingHasZeroGap()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(5, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(4000), 0, 101);
        var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 1500);
        Assert.Null(hit);
    }

    [Fact]
    public void FindOwnWallBeyondLimitPerpendicularWallWithinLimitReturnsNull()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(5, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 0, 102);
        var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(3000), 1500);
        Assert.Null(hit);
    }

    [Fact]
    public void FindOwnWallBeyondLimitPerpendicularWallBeyondLimitReturnsWallAndGap()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(5, 0, 0), new XYZ(0, 1, 0), UnitManager.MmToFoot(2000), 0, 103);
        var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(4000), 1500);
        Assert.NotNull(hit);
        Assert.Equal(103L, hit.Value.Wall.HostId);
        Assert.Equal(2000, UnitManager.FootToWholeMm(hit.Value.Gap));
    }

    [Fact]
    public void FindOwnWallBeyondLimitDiagonalWallIsIgnored()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), new XYZ(1, 1, 0).Normalize(), UnitManager.MmToFoot(5000), 0, 104);
        var hit = PlanWallAxes.FindOwnWallBeyondLimit([wall], new XYZ(0, 1, 0), UnitManager.MmToFoot(4000), 1500);
        Assert.Null(hit);
    }

    [Theory]
    [InlineData(1000, 500, 500)]
    [InlineData(1000, 2000, 1000)]
    public void CalculateWallGapParallelWallMeasuresPerpDistance(double wallPerpMm, double linePerpMm, double expectedMm)
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(wallPerpMm), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, 1);
        double gap = PlanWallAxes.CalculateWallGap(wall, new XYZ(0, 1, 0), UnitManager.MmToFoot(linePerpMm));
        Assert.Equal(expectedMm, UnitManager.FootToWholeMm(gap));
    }

    [Theory]
    [InlineData(1000, 4000, 2500, 0)]    // line cuts across wall (min=1000, max=4000, perp=2500) -> 0
    [InlineData(1000, 4000, 1000, 0)]    // line at start end -> 0
    [InlineData(1000, 4000, 4000, 0)]    // line at finish end -> 0
    [InlineData(1000, 4000, 5000, 1000)] // line beyond max (5000 - 4000) -> 1000
    [InlineData(1000, 4000, 300, 700)]   // line before min (1000 - 300) -> 700
    public void CalculateWallGapPerpendicularWallMeasuresToNearestEndOrZeroIfCrossing(
        double startYMm, double endYMm, double lineYMm, double expectedGapMm)
    {
        double lengthMm = Math.Abs(endYMm - startYMm);
        XYZ dir = endYMm >= startYMm ? new XYZ(0, 1, 0) : new XYZ(0, -1, 0);
        var wall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(startYMm), 0), dir, UnitManager.MmToFoot(lengthMm), 0, 2);
        double gap = PlanWallAxes.CalculateWallGap(wall, new XYZ(0, 1, 0), UnitManager.MmToFoot(lineYMm));
        Assert.Equal(expectedGapMm, UnitManager.FootToWholeMm(gap));
    }

    [Fact]
    public void CalculateWallGapDiagonalWallReturnsZero()
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, 0, 0), new XYZ(1, 1, 0).Normalize(), UnitManager.MmToFoot(5000), 0, 3);
        double gap = PlanWallAxes.CalculateWallGap(wall, new XYZ(0, 1, 0), UnitManager.MmToFoot(4000));
        Assert.Equal(0, gap);
    }

    [Theory]
    [InlineData(1000, 500, 500)]
    [InlineData(-1000, 500, -1500)]
    [InlineData(500, 500, 0)]
    public void CalculateSignedWallGapParallelWallPreservesSign(double wallPerpMm, double linePerpMm, double expectedSignedMm)
    {
        var wall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(wallPerpMm), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, 1);
        double signedGap = PlanWallAxes.CalculateSignedWallGap(wall, new XYZ(0, 1, 0), UnitManager.MmToFoot(linePerpMm));
        Assert.Equal(expectedSignedMm, Math.Round(UnitManager.FootToMm(signedGap), 6));
    }

    [Theory]
    [InlineData(-800, 800, true, 1600)]
    [InlineData(-750, 750, false, 0)]
    [InlineData(800, 1400, false, 0)]
    public void FindOwnWallBeyondLimitChecksOppositeSideSpanAsWallToWall(
        double firstWallMm, double secondWallMm, bool expectedRejected, double expectedGapMm)
    {
        PlanWallAxes.Axis[] walls =
        [
            new(new XYZ(0, UnitManager.MmToFoot(firstWallMm), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, 1),
            new(new XYZ(0, UnitManager.MmToFoot(secondWallMm), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(3000), 0, 2),
        ];

        (PlanWallAxes.Axis Wall, double Gap)? found = PlanWallAxes.FindOwnWallBeyondLimit(
            walls, new XYZ(0, 1, 0), 0, DimensionThresholds.OwnWallMaxMm);

        Assert.Equal(expectedRejected, found.HasValue);
        if (found is { Gap: double gap })
        {
            Assert.Equal(expectedGapMm, UnitManager.FootToWholeMm(gap));
        }
    }

    private static RoomLineCornerJoin.AxisSpan Span(double alongMinMm, double alongMaxMm, double perpMm) =>
        Line(UnitManager.MmToFoot(alongMinMm), UnitManager.MmToFoot(alongMaxMm), UnitManager.MmToFoot(perpMm));

    private static PlanWallAxes.Axis Wall(double alongMm, double lengthMm, double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(alongMm), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(lengthMm),
            0,
            7);

    private static PlanWallAxes.Axis ParallelWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(500), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(2000),
            0,
            7);

    private static PlanWallAxes.Axis LongParallelWall(double perpMm) =>
        new(
            new XYZ(UnitManager.MmToFoot(-1000), UnitManager.MmToFoot(perpMm), 0),
            new XYZ(1, 0, 0),
            UnitManager.MmToFoot(8000),
            0,
            7);

    private static PlanWallAxes.Axis HorizontalWall(double y, double halfWidth = 0) =>
        new(new XYZ(-10, y, 0), new XYZ(1, 0, 0), 40, halfWidth);
}
