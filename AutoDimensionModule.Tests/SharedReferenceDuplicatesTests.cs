using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SharedReferenceDuplicatesTests
{
    private static readonly DimLine TestLine = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);

    private static RoomRef Room(long id) => new(new ElementId(id), 0, XYZ.Zero);

    [Fact]
    public void Stage13RoomIdsMergeOwnedAndEnteredRooms()
    {
        DimLine line = TestLine with { Rooms = [Room(10)], EnteredRooms = [Room(10), Room(20)] };

        IReadOnlyList<long> roomIds = ReferenceLedger.CollectRoomIds(line);

        Assert.Equal([10L, 20L], roomIds);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 2, false)]
    [InlineData(1, 2, false)]
    [InlineData(2, 2, true)]
    [InlineData(3, 2, false)]
    public void FullyDuplicatedRequiresNonemptyAndEntireFaceSet(int duplicateCount, int faceCount, bool expected)
    {
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            DuplicateFaces = duplicateCount,
            ReferenceFaceCount = faceCount,
        };

        Assert.Equal(expected, line.AllFacesDuplicated);
    }

}
