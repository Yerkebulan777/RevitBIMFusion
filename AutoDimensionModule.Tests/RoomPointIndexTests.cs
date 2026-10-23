using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomPointIndexTests
{
    private static LabelPoint[] Rect(double minX, double minY, double maxX, double maxY) =>
        [new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY)];

    [Fact]
    public void FindsRoomContainingPointAndNullOutside()
    {
        var rooms = new RoomPointIndex<string>();
        rooms.Add("a", [Rect(0, 0, 12, 8)]);
        rooms.Add("b", [Rect(12, 0, 20, 8)]);

        Assert.Equal("a", rooms.FindRoomAt(new LabelPoint(3, 4)));
        Assert.Equal("b", rooms.FindRoomAt(new LabelPoint(15, 4)));
        Assert.Null(rooms.FindRoomAt(new LabelPoint(25, 4)));
        Assert.Null(rooms.FindRoomAt(new LabelPoint(3, -1)));
    }

    [Fact]
    public void HoleIsOutsideRoomRegardlessOfWinding()
    {
        var rooms = new RoomPointIndex<string>();
        LabelPoint[] hole = Rect(4, 4, 6, 6);
        rooms.Add("a", [Rect(0, 0, 10, 10), hole]);
        var reversed = new RoomPointIndex<string>();
        reversed.Add("a", [Rect(0, 0, 10, 10), [.. Enumerable.Reverse(hole)]]);

        Assert.Null(rooms.FindRoomAt(new LabelPoint(5, 5)));
        Assert.Null(reversed.FindRoomAt(new LabelPoint(5, 5)));
        Assert.Equal("a", rooms.FindRoomAt(new LabelPoint(2, 5)));
    }

    [Fact]
    public void ConcaveRoomExcludesNotch()
    {
        var rooms = new RoomPointIndex<string>();
        rooms.Add("L", [[new(0, 0), new(10, 0), new(10, 4), new(4, 4), new(4, 10), new(0, 10)]]);

        Assert.Equal("L", rooms.FindRoomAt(new LabelPoint(2, 8)));
        Assert.Equal("L", rooms.FindRoomAt(new LabelPoint(8, 2)));
        Assert.Null(rooms.FindRoomAt(new LabelPoint(8, 8)));
    }

    [Fact]
    public void OverlapReturnsFirstAddedAndLargeRoomSpansManyCells()
    {
        var rooms = new RoomPointIndex<string>();
        rooms.Add("big", [Rect(-200, -200, 200, 200)]);
        rooms.Add("inner", [Rect(0, 0, 5, 5)]);

        Assert.Equal("big", rooms.FindRoomAt(new LabelPoint(2, 2)));
        Assert.Equal("big", rooms.FindRoomAt(new LabelPoint(-150, 170)));
    }

    [Fact]
    public void DegenerateLoopsAreSkipped()
    {
        var rooms = new RoomPointIndex<string>();
        rooms.Add("line", [[new(0, 0), new(5, 0)]]);
        rooms.Add("none", []);

        Assert.Equal(0, rooms.Count);
        Assert.Null(rooms.FindRoomAt(new LabelPoint(1, 0)));
    }
}
