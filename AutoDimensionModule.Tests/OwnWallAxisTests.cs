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

    [Fact]
    public void SmallRoomStrippedParallelWallBlocksFarCrossRoomMerge()
    {
        using var pairMin = new PairMinScoreScope();
        PlanWallAxes.Axis[] walls =
        [
            Wall(0, hostId: 2),
            Wall(1000, hostId: 1),
            Wall(1200, hostId: 4),
            new(new XYZ(UnitManager.MmToFoot(2000), 0, 0), North, 10, 0, HostId: 3),
        ];
        var context = new DimLineContext(new View(), new DimensionReferenceCounter(), walls, walls, new TraceIds());
        var smallRoom = new RoomRef(new ElementId(10), 20, new XYZ(UnitManager.MmToFoot(2000), UnitManager.MmToFoot(500), 0));
        DimLine loser = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(4000), 0, [smallRoom])
        {
            TraceId = 22,
            Weight = BoundaryWeight.Auxiliary,
            OwnBoundaryElementIds = [new ElementId(2)],
            Chords = [Autodesk.Revit.DB.Line.CreateBound(XYZ.Zero, new XYZ(UnitManager.MmToFoot(4000), 0, 0))],
        };
        DimLine winner = new(XYZ.BasisX, new XYZ(0, -1, 0), UnitManager.MmToFoot(500), UnitManager.MmToFoot(4600), -UnitManager.MmToFoot(1000), [smallRoom])
        {
            TraceId = 11,
            Weight = BoundaryWeight.Insulation,
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(3)],
            Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(UnitManager.MmToFoot(500), UnitManager.MmToFoot(1000), 0), new XYZ(UnitManager.MmToFoot(4600), UnitManager.MmToFoot(1000), 0))],
        };

        DimLine smallRoomLine = Assert.Single(RoomBoundaryFilter.FilterSmallRoomLines([loser, winner], context));
        Assert.True(smallRoomLine.PerpendicularOnly);
        Assert.Contains(2L, smallRoomLine.StrippedIds);

        var otherRoom = new RoomRef(new ElementId(20), 120, new XYZ(UnitManager.MmToFoot(2000), UnitManager.MmToFoot(2500), 0));
        DimLine farLine = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(5000), UnitManager.MmToFoot(1700), [otherRoom])
        {
            TraceId = 33,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(4), new ElementId(3)],
            Chords = [Autodesk.Revit.DB.Line.CreateBound(new XYZ(0, UnitManager.MmToFoot(1200), 0), new XYZ(UnitManager.MmToFoot(5000), UnitManager.MmToFoot(1200), 0))],
        };

        DimLineJournal.Lines.Clear();
        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([smallRoomLine, farLine], context);

        Assert.Equal(2, result.Count);
        Assert.Contains(DimLineJournal.Lines, text => text.Contains("wall-axis #" + smallRoomLine.TraceId + " 2 1700>1500", StringComparison.Ordinal));
    }

    private static PlanWallAxes.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, UnitManager.MmToFoot(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    private static string Gap(double feet) =>
        UnitManager.FootToWholeMm(Math.Abs(feet)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);
}
