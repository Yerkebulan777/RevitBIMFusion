using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using RevitUtils.Helpers;
using Xunit;
using static AutoDimensionModule.Tests.TestUnits;

namespace AutoDimensionModule.Tests;

public sealed class RoomInheritanceFilterTests
{
    private static Dictionary<long, RoomOutline> IndexOutlines(params RoomOutline[] outlines)
        => outlines.ToDictionary(static o => ElementIdHelper.GetRaw(o.Room.Id));

    private static RoomOutline SquareRoom(long id, double x0Mm, double y0Mm, double x1Mm, double y1Mm)
    {
        IReadOnlyList<XYZ> outer =
        [
            new XYZ(Mm(x0Mm), Mm(y0Mm), 0),
            new XYZ(Mm(x1Mm), Mm(y0Mm), 0),
            new XYZ(Mm(x1Mm), Mm(y1Mm), 0),
            new XYZ(Mm(x0Mm), Mm(y1Mm), 0),
        ];
        return new RoomOutline(new RoomRef(new ElementId(id), 100), [outer]);
    }

    private static DimLine MakeLine(int traceId, double alongMinMm, double alongMaxMm, double perpMm, params RoomRef[] rooms)
        => new(XYZ.BasisX, XYZ.BasisY, Mm(alongMinMm), Mm(alongMaxMm), Mm(perpMm), [.. rooms])
        {
            TraceId = traceId,
            IsPerimeter = rooms.Length == 0,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(traceId)],
        };

    [Fact]
    public void BuildMergedLinePerimeterAndRoomOutsideRoomDropsRoomAndStaysPerimeter()
    {
        RoomOutline room = SquareRoom(10, 0, -2000, 4000, -500);
        DimLine perimeter = MakeLine(1, 0, 4000, 1000);
        DimLine roomLine = MakeLine(2, 0, 3000, -1000, room.Room);
        MergeFrame pair = MergeFrame.Create(perimeter, roomLine);

        DimLine merged = RoomMergePair.BuildPlanLine(pair, perimeter.Span, [], roomOutlines: IndexOutlines(room));

        Assert.Empty(merged.Rooms);
        Assert.True(merged.IsPerimeter);
    }

    [Fact]
    public void BuildMergedLinePerimeterAndRoomInsideRoomKeepsRoomAndStaysPerimeter()
    {
        RoomOutline room = SquareRoom(10, 1000, -1000, 2000, 1000);
        DimLine perimeter = MakeLine(1, 0, 4000, 0);
        DimLine roomLine = MakeLine(2, 0, 3000, 500, room.Room);
        MergeFrame pair = MergeFrame.Create(perimeter, roomLine);

        DimLine merged = RoomMergePair.BuildMergedLine(pair, perimeter.Span, roomOutlines: IndexOutlines(room));

        Assert.Equal([room.Room.Id], merged.Rooms.Select(static r => r.Id));
        Assert.True(merged.IsPerimeter);
    }

    [Fact]
    public void BuildMergedLineRoomAAndRoomBOnAxisInsideAOutsideBKeepsOnlyA()
    {
        RoomOutline roomInside = SquareRoom(10, 1000, -1000, 2000, 1000);
        RoomOutline roomOutside = SquareRoom(20, 0, -3000, 5000, -1000);
        DimLine left = MakeLine(1, 0, 5000, 500, roomInside.Room);
        DimLine right = MakeLine(2, 0, 5000, -1500, roomOutside.Room);
        MergeFrame pair = MergeFrame.Create(left, right);

        // Axis y=0 crosses roomInside away from the endpoints and midpoint, and stays outside roomOutside.
        DimLine merged = RoomMergePair.BuildMergedLine(pair, left.Span with { PerpOffset = Mm(0) }, roomOutlines: IndexOutlines(roomInside, roomOutside));

        Assert.Equal([roomInside.Room.Id], merged.Rooms.Select(static r => r.Id));
        Assert.False(merged.IsPerimeter);
    }

    [Fact]
    public void BuildMergedLineTwoRoomLinesOutsideBothRoomsKeepsRoomsWithoutBecomingPerimeter()
    {
        RoomOutline roomA = SquareRoom(10, 0, 1000, 5000, 3000);
        RoomOutline roomB = SquareRoom(20, 0, -3000, 5000, -1000);
        DimLine left = MakeLine(1, 0, 5000, 1500, roomA.Room);
        DimLine right = MakeLine(2, 0, 5000, -1500, roomB.Room);
        MergeFrame pair = MergeFrame.Create(left, right);

        DimLine merged = RoomMergePair.BuildMergedLine(pair, left.Span with { PerpOffset = Mm(0) }, roomOutlines: IndexOutlines(roomA, roomB));

        Assert.Equal([roomA.Room.Id, roomB.Room.Id], merged.Rooms.Select(static r => r.Id));
        Assert.False(merged.IsPerimeter);
    }

    [Fact]
    public void AbsorbLineDataKeepsWinnerRoomAndFiltersOnlyIncomingRooms()
    {
        RoomOutline winnerRoom = SquareRoom(10, 0, 2000, 4000, 4000);
        RoomOutline outsideRoom = SquareRoom(20, 0, -2000, 4000, -500);
        RoomOutline crossedRoom = SquareRoom(30, 1000, -200, 2000, 200);
        DimLine won = MakeLine(1, 0, 4000, 0, winnerRoom.Room);
        DimLine lost = MakeLine(2, 0, 4000, -1000, outsideRoom.Room, crossedRoom.Room);

        DimLine absorbed = RoomMergePair.AbsorbLineData(won, lost, IndexOutlines(winnerRoom, outsideRoom, crossedRoom));

        Assert.Equal([winnerRoom.Room.Id, crossedRoom.Room.Id], absorbed.Rooms.Select(static r => r.Id));
        Assert.False(absorbed.IsPerimeter);
    }

    [Fact]
    public void PrepareRetainedSourceKeepsExistingRoomsAfterTrim()
    {
        RoomOutline leftRoom = SquareRoom(10, 0, -1000, 2000, 1000);
        RoomOutline rightRoom = SquareRoom(20, 3000, -1000, 5000, 1000);
        DimLine source = MakeLine(1, 0, 5000, 0, leftRoom.Room, rightRoom.Room) with
        {
            ReferenceKeys = ["A", "B", "C"],
        };
        var faces = new List<PlanLineDimensioner.PickedFace>
        {
            new(new TestReference(new ElementId(1)), [new XYZ(Mm(100), 0, 0)], 1, WitnessHost.Crossing) { StableKey = "A" },
            new(new TestReference(new ElementId(2)), [new XYZ(Mm(1500), 0, 0)], 2, WitnessHost.Crossing) { StableKey = "B" },
            new(new TestReference(new ElementId(3)), [new XYZ(Mm(4500), 0, 0)], 3, WitnessHost.Crossing) { StableKey = "C" },
        };
        var fact = new ChainFact(0, false, 1, 0, 0,
        [
            new WitnessFact(100, -50, 50, 1, WitnessHost.Crossing),
            new WitnessFact(1500, -50, 50, 2, WitnessHost.Crossing),
            new WitnessFact(4500, -50, 50, 3, WitnessHost.Crossing),
        ], 0);

        var retained = DimensionChainRequests.PrepareRetainedSource(
            source,
            new PreparedDimensionReferences(faces, []),
            fact,
            [0, 1],
            rememberRemoved: true);

        Assert.NotNull(retained);
        Assert.Equal([leftRoom.Room.Id, rightRoom.Room.Id], retained!.Value.Source.Rooms.Select(static r => r.Id));
        Assert.False(retained.Value.Source.IsPerimeter);
    }

    [Fact]
    public void RoomOutlineIntersectsRespectsHolesAndHandlesEmptyLoops()
    {
        IReadOnlyList<XYZ> outer =
        [
            new XYZ(Mm(0), Mm(0), 0),
            new XYZ(Mm(8000), Mm(0), 0),
            new XYZ(Mm(8000), Mm(8000), 0),
            new XYZ(Mm(0), Mm(8000), 0),
        ];
        IReadOnlyList<XYZ> hole =
        [
            new XYZ(Mm(2000), Mm(2000), 0),
            new XYZ(Mm(6000), Mm(2000), 0),
            new XYZ(Mm(6000), Mm(6000), 0),
            new XYZ(Mm(2000), Mm(6000), 0),
        ];
        RoomOutline outline = new(new RoomRef(new ElementId(10), 100), [outer, hole]);

        AxisSpan insideHole = new(XYZ.BasisX, XYZ.BasisY, Mm(3000), Mm(5000), Mm(4000));
        AxisSpan crossesRing = new(XYZ.BasisX, XYZ.BasisY, Mm(1000), Mm(7000), Mm(4000));

        Assert.False(outline.Intersects(insideHole));
        Assert.True(outline.Intersects(crossesRing));

        RoomOutline empty = new(new RoomRef(new ElementId(20), 0), [[]]);
        Assert.False(empty.Intersects(crossesRing));
    }

    [Fact]
    public void FilterRoomsForSpanKeepsRoomWhenOutlineIsMissing()
    {
        RoomRef unknown = new(new ElementId(999), 50);
        RoomOutline other = SquareRoom(10, 0, 0, 1000, 1000);
        AxisSpan span = new(XYZ.BasisX, XYZ.BasisY, Mm(5000), Mm(6000), Mm(5000));

        IReadOnlyList<RoomRef> kept = DimLine.FilterRoomsForSpan(
            [unknown, other.Room], span, IndexOutlines(other), keepWhenEmpty: false);

        Assert.Equal([unknown.Id], kept.Select(static r => r.Id));
    }
}
