using System.Globalization;
using AutoDimensionModule.Core;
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
        RoomHoleGridReach.Axis near = Wall(0, hostId: 1);
        RoomHoleGridReach.Axis far = Wall(farMm, hostId: 2);
        double farPerp = UnitManager.MmToFoot(farMm);

        string? atKept = RoomLineMerger.OwnWallAxisMiss([near], [far], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11);
        string? atMiddle = RoomLineMerger.OwnWallAxisMiss([near], [far], North, farPerp / 2, frameTraceId: 10, itemTraceId: 11);

        Assert.Null(atMiddle);
        Assert.Equal("wall-axis #11 2 " + Gap(farPerp) + ">" + Mm(limit), atKept);
    }

    [Fact]
    public void AxisAtTheLimitHolds()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        RoomHoleGridReach.Axis wall = Wall(0, hostId: 4);
        double perp = UnitManager.MmToFoot(limit);

        Assert.Null(RoomLineMerger.OwnWallAxisMiss([wall], [], North, perp, frameTraceId: 3, itemTraceId: 4));
    }

    [Fact]
    public void NoParallelOwnWallDoesNotBlock()
    {
        RoomHoleGridReach.Axis end = new(new XYZ(0, 0, 0), new XYZ(0, 1, 0), 10, 0, HostId: 8);

        Assert.Null(RoomLineMerger.OwnWallAxisMiss([end], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
        Assert.Null(RoomLineMerger.OwnWallAxisMiss([], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
    }

    // Среднее до своих параллельных: две стены 0 и 600 мм → 300. Перпендикулярная и пустой список — null.
    [Fact]
    public void MeanOwnWallMmAveragesParallelOnly()
    {
        RoomLineCornerJoin.AxisSpan line = new(new XYZ(1, 0, 0), North, 0, 10, 0);
        RoomHoleGridReach.Axis near = Wall(0, hostId: 1);
        RoomHoleGridReach.Axis far = Wall(600, hostId: 2);
        RoomHoleGridReach.Axis end = new(new XYZ(0, 0, 0), North, 10, 0, HostId: 3);

        Assert.Equal(300, RoomHoleGridReach.MeanOwnWallMm(line, [near, far]));
        Assert.Null(RoomHoleGridReach.MeanOwnWallMm(line, [end]));
        Assert.Null(RoomHoleGridReach.MeanOwnWallMm(line, []));
    }

    private static RoomHoleGridReach.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, UnitManager.MmToFoot(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static string Gap(double feet) =>
        UnitManager.FootToWholeMm(Math.Abs(feet)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);
}
