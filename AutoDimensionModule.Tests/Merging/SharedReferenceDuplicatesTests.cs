using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using Autodesk.Revit.DB;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SharedReferenceDuplicatesTests
{
    private static readonly DimLine TestLine = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);

    private static RoomRef Room(long id) => new(new ElementId(id), 0);

    [Fact]
    public void Stage13RoomIdsMergeOwnedAndEnteredRooms()
    {
        DimLine line = TestLine with { Rooms = [Room(10)], EnteredRooms = [Room(10), Room(20)] };

        IReadOnlyList<long> roomIds = DimensionChainRequests.CollectRoomIds(line);

        Assert.Equal([10L, 20L], roomIds);
    }
}
