using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class OwnWallAxisTests
{
    private static readonly XYZ North = new(0, 1, 0);

    [Fact]
    public void KeptAxisFarFromTheOtherLineWallMissesWhileTheMiddleStillHolds()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        double farMm = limit + 1000;
        PlanWallAxes.Axis near = Wall(0, hostId: 1);
        PlanWallAxes.Axis far = Wall(farMm, hostId: 2);
        double farPerp = UnitManager.MmToFoot(farMm);

        string? atKept = RoomMergePair.GetPairWallDistanceRejection([near], [far], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11);
        string? atMiddle = RoomMergePair.GetPairWallDistanceRejection([near], [far], North, farPerp / 2, frameTraceId: 10, itemTraceId: 11);

        Assert.Null(atMiddle);
        Assert.Equal("wall-axis #11 2 " + Gap(farPerp) + ">" + Mm(limit), atKept);
    }

    [Fact]
    public void AxisAtTheLimitHolds()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis wall = Wall(0, hostId: 4);
        double perp = UnitManager.MmToFoot(limit);

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([wall], [], North, perp, frameTraceId: 3, itemTraceId: 4));
    }

    [Fact]
    public void OpposingNormalsHalveTheOwnWallLimit()
    {
        double halfLimit = DimensionThresholds.OwnWallMaxMm / 2.0;
        PlanWallAxes.Axis wall = Wall(0, hostId: 4);
        double atHalf = UnitManager.MmToFoot(halfLimit);
        double beyondHalf = UnitManager.MmToFoot(halfLimit + 1);

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([wall], [], North, atHalf, frameTraceId: 3, itemTraceId: 4, shiftOpposes: true));
        Assert.Equal("wall-axis #3 4 " + Gap(beyondHalf) + ">" + Mm(halfLimit),
            RoomMergePair.GetPairWallDistanceRejection([wall], [], North, beyondHalf, frameTraceId: 3, itemTraceId: 4, shiftOpposes: true));
    }

    [Fact]
    public void PerpendicularOwnWallBlocksWhenBeyondLimit()
    {
        PlanWallAxes.Axis end = new(new XYZ(0, 0, 0), new XYZ(0, 1, 0), 10, 0, HostId: 8);

        Assert.Equal("wall-axis #1 8 " + Gap(UnitManager.MmToFoot(149352)) + ">1500",
            RoomMergePair.GetPairWallDistanceRejection([end], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([end], [], North, newPerp: 5, frameTraceId: 1, itemTraceId: 2));
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
    }

    private static PlanWallAxes.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, UnitManager.MmToFoot(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static string Gap(double feet) =>
        UnitManager.FootToWholeMm(Math.Abs(feet)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);
}
