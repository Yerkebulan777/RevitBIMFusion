using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanAxisPositionsTests
{
    [Fact]
    public void BlockedForwardStepStillAllowsReverseSteps()
    {
        double[] positions = PlanAxisPositions.BuildAxes(1200, 1, 4, shift => shift < 0 && shift >= -500);

        Assert.Equal([1200, 950, 700], positions);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void PositionsAdvanceInBothDirectionsIn250MmSteps(double sign)
    {
        double[] expected = sign > 0
            ? [1200, 1450, 1700, 1950, 2200, 950, 700, 450, 200]
            : [1200, 950, 700, 450, 200, 1450, 1700, 1950, 2200];
        double[] positions = PlanAxisPositions.BuildAxes(1200, sign, 4, _ => true);
        Assert.Equal(expected, positions);
    }

    [Fact]
    public void ConfiguredStepCountAndOneMeterLimitBoundThePositions()
    {
        Assert.Equal([0, 250, 500, 750, -250, -500, -750], PlanAxisPositions.BuildAxes(0, 1, 3, _ => true));
        Assert.Equal([0, 250, 500, 750, 1000, -250, -500, -750, -1000], PlanAxisPositions.BuildAxes(0, 1, 99, _ => true));
        Assert.Equal([0], PlanAxisPositions.BuildAxes(0, 1, 0, _ => true));
    }

    [Fact]
    public void RejectedStepDoesNotCreateAHalfStepOrJumpBeyondIt()
    {
        Assert.Equal([1200], PlanAxisPositions.BuildAxes(1200, 1, 4, _ => false));
        Assert.Equal([1200, 1450, 950], PlanAxisPositions.BuildAxes(1200, 1, 4, shift => Math.Abs(shift) < 500));
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(3000, true)]
    public void FineClearanceRejectsNarrowOverlappingParallelWall(double wallOffsetMm, bool allowed)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(10000), 0, []);
        var shortWall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(wallOffsetMm), 0), XYZ.BasisX, UnitManager.MmToFoot(1000), 0);

        Assert.Equal(allowed, PlanWallAxes.HasPlacementClearance(line, [shortWall], [], minClearanceMm: 3000));
    }

    [Theory]
    [InlineData(500, 500, false)]
    [InlineData(1200, 500, true)]
    [InlineData(1200, 2000, false)]
    [InlineData(2500, 2000, true)]
    public void MovementClearanceGrowsWithTheShiftBeyondOneMeter(double wallOffsetMm, double shiftMm, bool allowed)
    {
        var before = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(10000), 0, []);
        DimLine after = before with { PerpOffset = UnitManager.MmToFoot(shiftMm) };
        var wall = new PlanWallAxes.Axis(new XYZ(0, UnitManager.MmToFoot(wallOffsetMm), 0), XYZ.BasisX, UnitManager.MmToFoot(10000), 0);

        Assert.Equal(allowed, PlanWallAxes.HasMovementClearance(before, after, [wall], []));
    }
}
