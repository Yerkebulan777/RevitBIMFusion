using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using Autodesk.Revit.DB;
using Xunit;

namespace AutoDimensionModule.Tests;

public class SharedReferenceDuplicatesTests
{
    private static readonly DimLine TestLine = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, []);

    private static RoomRef Room(long id) => new(new ElementId(id), 0, XYZ.Zero);

    [Theory]
    [InlineData(0, false, false, 3000, 1)]
    [InlineData(90, false, false, 3000, 1)]
    [InlineData(37, true, true, 2000, 1)]
    [InlineData(0, false, true, 3001, 0)]
    [InlineData(90, true, true, 3001, 0)]
    public void NeighbourGeometryUsesACommonFrame(double angleDegrees, bool reverseDirection, bool reverseNormal, double gapMm, int duplicates)
    {
        double angle = angleDegrees * Math.PI / 180;
        var direction = new XYZ(Math.Cos(angle), Math.Sin(angle), 0);
        var normal = new XYZ(-Math.Sin(angle), Math.Cos(angle), 0);
        double gap = RevitUtils.Helpers.UnitManager.MmToFoot(gapMm);
        var first = TestLine with { Direction = direction, ShiftNormal = normal };
        var second = first with
        {
            Direction = reverseDirection ? direction.Negate() : direction,
            ShiftNormal = reverseNormal ? normal.Negate() : normal,
            AlongMin = reverseDirection ? -10 : 0,
            AlongMax = reverseDirection ? 0 : 10,
            PerpOffset = reverseNormal ? -gap : gap,
        };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [1]], [["a"], ["a"]], [first, second]);

        Assert.Equal([duplicates, duplicates], result.Counts);
    }

    [Theory]
    [InlineData(30, false)]
    [InlineData(30.001, true)]
    public void Stage12RequiresMoreThanThirtyMillimetresOfOverlap(double overlapMm, bool gives)
    {
        DimLine first = TestLine with { AlongMax = RevitUtils.Helpers.UnitManager.MmToFoot(overlapMm) };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [1]], [["face"], ["face"]], [first, first]);

        Assert.Equal(gives ? [1, 1] : [0, 0], result.Counts);
    }

    [Theory]
    [InlineData(14.9, true)]
    [InlineData(15, false)]
    public void FacesWithDifferentKeysShareWhenCloserThanFifteenMillimetresAlong(double offsetMm, bool shared)
    {
        var result = ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a"], ["b"]], [TestLine, TestLine], [[1000], [1000 + offsetMm]]);

        Assert.Equal(shared ? [1, 1] : [0, 0], result.Counts);
    }

    [Fact]
    public void SameKeyStillSharesWhenPositionsDiffer()
    {
        var result = ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a"], ["a"]], [TestLine, TestLine], [[1000], [5000]]);

        Assert.Equal([1, 1], result.Counts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactKeyIsReservedBeforePositionalMatching(bool swapped)
    {
        string[][] faces = [["a", "b"], ["b"]];
        double[][] along = [[1000, 5000], [1005]];
        DimLine[] lines = [TestLine, TestLine];
        if (swapped)
        {
            faces = [faces[1], faces[0]];
            along = [along[1], along[0]];
        }

        var result = ReferenceLedger.CountSharedDuplicates([[1], [1]], faces, lines, along);

        Assert.Equal([1, 1], result.Counts);
    }

    [Fact]
    public void FacesReservedByKeyAreSkippedWhenLookingForNearest()
    {
        var result = ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a", "b"], ["b", "c"]], [TestLine, TestLine], [[1000, 1005], [1005, 1010]]);

        Assert.Equal([2, 2], result.Counts);
    }

    [Theory]
    [InlineData(1, 1, 3, true)]
    [InlineData(1, 2, 3, false)]
    [InlineData(1, 2, 4, true)]
    // Вес: 3 Brickwork, 4 Auxiliary. Близкие грани — дубль только у одного элемента или у двух Auxiliary.
    public void ClosePositionsNeedSameElementOrBothAuxiliary(long firstHost, long secondHost, int weight, bool shared)
    {
        var result = ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a"], ["b"]], [TestLine, TestLine], [[1000], [1010]],
            [[new(firstHost, (BoundaryWeight)weight)], [new(secondHost, (BoundaryWeight)weight)]]);

        Assert.Equal(shared ? [1, 1] : [0, 0], result.Counts);
    }

    [Fact]
    public void PositionsMustBeOnePerFace()
    {
        _ = Assert.Throws<ArgumentException>(() => ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a", "b"], ["a"]], [TestLine, TestLine], [[1000], [1000]]));
    }

    [Fact]
    public void ClosePositionsPairOneToOne()
    {
        var result = ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a", "b"], ["c"]], [TestLine, TestLine], [[1000, 1010], [1005]]);

        Assert.Equal([1, 1], result.Counts);
    }

    [Fact]
    public void PositionsAreComparedAlongTheSharedAxisAcrossStartsAndDirections()
    {
        DimLine second = TestLine with { Direction = XYZ.BasisX.Negate(), ShiftNormal = XYZ.BasisY.Negate(), AlongMin = -10, AlongMax = 0 };

        // First line runs 0..10 ft; the second runs backwards, so its start is at x = 10 ft: 1000 mm along it is x = 10 ft - 1000 mm.
        double fromEndMm = RevitUtils.Helpers.UnitManager.FootToMm(10) - 1000;
        var result = ReferenceLedger.CountSharedDuplicates(
            [[1], [1]], [["a"], ["b"]], [TestLine, second], [[fromEndMm + 5], [1000]]);

        Assert.Equal([1, 1], result.Counts);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void RoomHolePairNeedsNeitherSharedIdsNorRooms(bool roomHole, bool shared)
    {
        DimLine line = TestLine with { Weight = roomHole ? BoundaryWeight.RoomHole : BoundaryWeight.Brickwork };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [2]], [["a"], ["a"]], [line, line]);

        Assert.Equal(shared ? [1, 1] : [0, 0], result.Counts);
    }

    [Fact]
    public void RoomHoleNextToAnotherWeightStillNeedsSharedIdsOrRooms()
    {
        DimLine hole = TestLine with { Weight = BoundaryWeight.RoomHole };
        DimLine wall = TestLine with { Weight = BoundaryWeight.Brickwork };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [2]], [["a"], ["a"]], [hole, wall]);

        Assert.Equal([0, 0], result.Counts);
    }

    [Fact]
    public void PerpendicularLinesCannotDuplicateFaces()
    {
        var other = TestLine with { Direction = XYZ.BasisY, ShiftNormal = XYZ.BasisX };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [1]], [["a"], ["a"]], [TestLine, other]);

        Assert.Equal([0, 0], result.Counts);
        Assert.All(result.Partners, static partners => Assert.Empty(partners));
    }

    [Fact]
    public void NeighbourhoodDoesNotSpreadThroughAnIntermediateLine()
    {
        double step = RevitUtils.Helpers.UnitManager.MmToFoot(2000);
        DimLine[] lines = [TestLine, TestLine with { PerpOffset = step }, TestLine with { PerpOffset = step * 2 }];

        var result = ReferenceLedger.CountSharedDuplicates([[1], [1], [1]], [["a"], ["a"], ["a"]], lines);

        Assert.Equal([1, 1, 1], result.Counts);
        Assert.Equal([1], result.Partners[0]);
        Assert.Equal([0, 2], result.Partners[1]);
        Assert.Equal([1], result.Partners[2]);
    }

    [Fact]
    public void SharedFaceOnSharedElementCountsOnBothLines()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[1, 2], [2]],
            [["face-a", "face-b"], ["face-b", "face-c"]], [TestLine, TestLine]);

        Assert.Equal([1, 1], counts);
        Assert.Equal([1], partners[0].OrderBy(static i => i));
        Assert.Equal([0], partners[1].OrderBy(static i => i));
    }

    [Fact]
    public void SameFaceWithoutSharedElementOrRoomIsNotADuplicate()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[1], [2]],
            [["face-a"], ["face-a"]], [TestLine, TestLine]);

        Assert.Equal([0, 0], counts);
        Assert.Empty(partners[0]);
        Assert.Empty(partners[1]);
    }

    [Fact]
    public void SharedFaceOnSharedRoomCountsWithoutSharedElement()
    {
        DimLine first = TestLine with { Rooms = [Room(10)] };
        DimLine second = TestLine with { Rooms = [Room(10)] };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [2]], [["face"], ["face"]], [first, second]);

        Assert.Equal([1, 1], result.Counts);
        Assert.Equal([1], result.Partners[0]);
        Assert.Equal([0], result.Partners[1]);
    }

    [Fact]
    public void SharedFaceOnEnteredRoomCountsWithoutSharedElement()
    {
        DimLine first = TestLine with { EnteredRooms = [Room(10)] };
        DimLine second = TestLine with { Rooms = [Room(10)] };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [2]], [["face"], ["face"]], [first, second]);

        Assert.Equal([1, 1], result.Counts);
        Assert.Equal([1], result.Partners[0]);
        Assert.Equal([0], result.Partners[1]);
    }

    [Fact]
    public void Stage13RoomIdsMergeOwnedAndEnteredRooms()
    {
        DimLine line = TestLine with { Rooms = [Room(10)], EnteredRooms = [Room(10), Room(20)] };

        IReadOnlyList<long> roomIds = ReferenceLedger.CollectRoomIds(line);

        Assert.Equal([10L, 20L], roomIds);
    }

    [Fact]
    public void SharedRoomWithoutSharedFaceIsNotADuplicate()
    {
        DimLine first = TestLine with { Rooms = [Room(10)] };
        DimLine second = TestLine with { Rooms = [Room(10)] };

        var result = ReferenceLedger.CountSharedDuplicates([[1], [2]], [["face-a"], ["face-b"]], [first, second]);

        Assert.Equal([0, 0], result.Counts);
        Assert.Empty(result.Partners[0]);
        Assert.Empty(result.Partners[1]);
    }

    [Fact]
    public void EachSharedFaceCountsOnce()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[7], [7]],
            [["a", "a", "b"], ["a", "b"]], [TestLine, TestLine]);

        Assert.Equal([2, 2], counts);
        Assert.Equal([1], partners[0].OrderBy(static i => i));
        Assert.Equal([0], partners[1].OrderBy(static i => i));
    }

    [Fact]
    public void ThirdLineWithoutTheSharedElementStaysClear()
    {
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(
            [[1], [1], [9]],
            [["face"], ["face"], ["face"]], [TestLine, TestLine, TestLine]);

        Assert.Equal([1, 1, 0], counts);
        Assert.Equal([1], partners[0].OrderBy(static i => i));
        Assert.Equal([0], partners[1].OrderBy(static i => i));
        Assert.Empty(partners[2]);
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

    [Fact]
    public void AllFacesCanBeCoveredByDifferentPartners()
    {
        long[][] ids = [[1, 2], [1], [2]];
        string[][] faces = [["a", "a", "b"], ["a"], ["b"]];
        (int[] counts, int[][] partners) = ReferenceLedger.CountSharedDuplicates(ids, faces, [TestLine, TestLine, TestLine]);
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, [])
        {
            DuplicateFaces = counts[0],
            ReferenceFaceCount = faces[0].Distinct().Count(),
        };

        Assert.True(line.AllFacesDuplicated);
        Assert.Equal([1, 2], partners[0].OrderBy(static index => index));
    }
}
