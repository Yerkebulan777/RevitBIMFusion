using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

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
    public void NoParallelOwnWallDoesNotBlock()
    {
        PlanWallAxes.Axis end = new(new XYZ(0, 0, 0), new XYZ(0, 1, 0), 10, 0, HostId: 8);

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([end], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
    }

    [Fact]
    public void StrippedParallelWallStillBlocksAxisBeyondLimit()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        double farMm = limit + 500;
        double farPerp = UnitManager.MmToFoot(farMm);
        DimLine frame = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(4000), farPerp, [])
        {
            TraceId = 10,
            OwnBoundaryElementIds = [new ElementId(1)],
        };
        DimLine item = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(2000), UnitManager.MmToFoot(500), [])
        {
            TraceId = 11,
            PerpendicularOnly = true,
            StrippedIds = [2],
        };
        ILookup<long, PlanWallAxes.Axis> own = new[] { Wall(farMm, hostId: 1), Wall(0, hostId: 2) }.ToLookup(static wall => wall.HostId);

        string? rejection = RoomMergePair.GetOwnWallRejectionReason(MergeFrame.Create(frame, item), farPerp, own);

        Assert.Equal("wall-axis #11 2 " + Gap(farPerp) + ">" + Mm(limit), rejection);
        Assert.Null(RoomMergePair.FindFarthestOwnWallGap(item, own));
    }

    private static PlanWallAxes.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, UnitManager.MmToFoot(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static string Gap(double feet) =>
        UnitManager.FootToWholeMm(Math.Abs(feet)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);
}
