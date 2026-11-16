using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanAxisPositionsTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void PositionsAdvanceOnlyAlongTheShiftNormalIn250MmSteps(double sign)
    {
        double[] expected = sign > 0 ? [1200, 1450, 1700, 1950, 2200] : [1200, 950, 700, 450, 200];
        double[] positions = PlanAxisPositions.BuildAxes(1200, sign, 4, _ => true);
        Assert.Equal(expected, positions);
    }

    [Fact]
    public void ConfiguredStepCountAndOneMeterLimitBoundThePositions()
    {
        Assert.Equal([0, 250, 500, 750], PlanAxisPositions.BuildAxes(0, 1, 3, _ => true));
        Assert.Equal([0, 250, 500, 750, 1000], PlanAxisPositions.BuildAxes(0, 1, 99, _ => true));
        Assert.Equal([0], PlanAxisPositions.BuildAxes(0, 1, 0, _ => true));
    }

    [Fact]
    public void RejectedStepDoesNotCreateAHalfStepOrJumpBeyondIt()
    {
        Assert.Equal([1200], PlanAxisPositions.BuildAxes(1200, 1, 4, _ => false));
        Assert.Equal([1200, 1450], PlanAxisPositions.BuildAxes(1200, 1, 4, shift => shift < 500));
    }

    [Theory]
    [InlineData(1, -250, false)]
    [InlineData(-1, -250, false)]
    [InlineData(1, 0, true)]
    [InlineData(-1, 0, true)]
    [InlineData(1, 250, true)]
    [InlineData(-1, 250, true)]
    [InlineData(1, 750, true)]
    [InlineData(-1, 750, true)]
    [InlineData(1, 1000, true)]
    [InlineData(-1, 1000, true)]
    [InlineData(1, 125, false)]
    [InlineData(-1, 125, false)]
    [InlineData(1, 1250, false)]
    [InlineData(-1, 1250, false)]
    public void FinalPositionPreservesTheOriginalForwardStepGrid(double sign, double shiftMm, bool allowed)
    {
        var traces = new TraceIds();
        int parent = traces.Allocate();
        ChainFact original = Fact(parent, 1200, sign);
        double finalY = 1200 + sign * shiftMm;
        var line = new DimLine(XYZ.BasisX, new XYZ(0, sign, 0), 0, UnitManager.MmToFoot(3000), UnitManager.MmToFoot(sign * finalY), []);

        Assert.Equal(allowed, PlanAxisPositions.StaysWithinOriginalAxisCap(line, [original], traces, [parent]));
    }

    [Theory]
    [InlineData(0, 40, 0, false)]
    [InlineData(0, 40, 40, false)]
    [InlineData(0, 250, 500, true)]
    [InlineData(0, 250, 0, false)]
    public void FinalMergeChecksEveryOriginalParentThroughTheTraceAncestry(double first, double second, double merged, bool allowed)
    {
        var traces = new TraceIds();
        int a = traces.Allocate(), b = traces.Allocate();
        int joint = traces.Allocate(a, b);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(3000), UnitManager.MmToFoot(merged), []);

        Assert.Equal(allowed, PlanAxisPositions.StaysWithinOriginalAxisCap(line, [Fact(a, first, 1), Fact(b, second, 1)], traces, [joint]));
    }

    [Theory]
    [InlineData(90, 1, 250, true)]
    [InlineData(90, -1, 250, true)]
    [InlineData(30, 1, 250, true)]
    [InlineData(30, -1, -250, false)]
    [InlineData(30, 1, 125, false)]
    public void FinalShiftDirectionFollowsVerticalAndObliqueNormals(double degrees, double sign, double shiftMm, bool allowed)
    {
        double angle = degrees * Math.PI / 180;
        var direction = new XYZ(Math.Cos(angle), Math.Sin(angle), 0);
        XYZ canonicalNormal = XYZ.BasisZ.CrossProduct(direction);
        XYZ shiftNormal = canonicalNormal * sign;
        ChainFact original = Fact(1, 1200, sign) with
        {
            Dx = direction.X,
            Dy = direction.Y,
            ShiftNormal = new LabelPoint(shiftNormal.X, shiftNormal.Y),
        };
        double position = sign * (1200 + sign * shiftMm);
        var line = new DimLine(direction, shiftNormal, 0, UnitManager.MmToFoot(3000), UnitManager.MmToFoot(position), []);

        Assert.Equal(allowed, PlanAxisPositions.StaysWithinOriginalAxisCap(line, [original], new TraceIds(), [1]));
    }

    [Theory]
    [InlineData(50, 50, true)]
    [InlineData(50, 300, true)]
    [InlineData(50, 1050, false)]
    [InlineData(50, 125, false)]
    public void FineShiftedParentAllowsStepOffsetsWithinOneMeterCap(double fineMm, double finalShiftMm, bool allowed)
    {
        var traces = new TraceIds();
        int parent = traces.Allocate();
        ChainFact original = Fact(parent, 1200, 1);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, UnitManager.MmToFoot(3000), UnitManager.MmToFoot(1200 + finalShiftMm), []);

        Assert.Equal(allowed, PlanAxisPositions.StaysWithinOriginalAxisCap(line, [original], traces, [parent], _ => fineMm));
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

    private static ChainFact Fact(int trace, double axis, double sign) => new(0, false, 1, 0, axis, [], [], 3000, "", 0, TraceId: trace)
    {
        ShiftNormal = new LabelPoint(0, sign),
    };
}
