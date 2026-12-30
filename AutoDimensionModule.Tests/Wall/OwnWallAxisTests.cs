using System.Globalization;
using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using AutoDimensionModule.Walls;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class OwnWallAxisTests
{
    private static readonly XYZ North = new(0, 1, 0);

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 3)]
    public void OwnWallsAreReadOnceAndOnlyLoggingNeedsTheRemainingWalls(bool logging, int expectedReads)
    {
        int reads = 0;
        bool previous = DimLineJournal.LogEnabled;
        try
        {
            DimLineJournal.LogEnabled = logging;
            string? miss = RoomMergePair.GetPairWallDistanceRejection(Walls(1600, -2000), Walls(100), North, 0, 10, 11);
            Assert.StartsWith("wall-axis #10 1600 ", miss);
            Assert.Equal(expectedReads, reads);
            if (logging)
            {
                Assert.Contains("own-max=-2000(2000)/100(100)", DimLineJournal.Lines.Last());
            }
        }
        finally
        {
            DimLineJournal.LogEnabled = previous;
        }

        IEnumerable<PlanWallAxes.Axis> Walls(params int[] offsets)
        {
            foreach (int offset in offsets)
            {
                reads++;
                yield return Wall(offset, hostId: Math.Abs(offset));
            }
        }
    }

    [Fact]
    public void KeptAxisFarFromTheOtherLineWallMissesButMiddleHoldsWhenEachWallIsWithinLimit()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        double farMm = limit + 1000;
        PlanWallAxes.Axis near = Wall(0, hostId: 1);
        PlanWallAxes.Axis far = Wall(farMm, hostId: 2);
        double farPerp = UnitManager.MmToFoot(farMm);

        string? atKept = RoomMergePair.GetPairWallDistanceRejection([near], [far], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11);
        string? atMiddle = RoomMergePair.GetPairWallDistanceRejection([near], [far], North, farPerp / 2, frameTraceId: 10, itemTraceId: 11);

        Assert.StartsWith("wall-axis #11 2 " + Gap(farPerp) + ">" + Mm(limit) + " @", atKept);
        Assert.Null(atMiddle);

        PlanWallAxes.Axis withinSpan = Wall(limit, hostId: 3);
        double withinPerp = UnitManager.MmToFoot(limit);
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([near], [withinSpan], North, withinPerp / 2, frameTraceId: 10, itemTraceId: 11));
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([Wall(-limit, hostId: 6)], [Wall(limit, hostId: 7)], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11));
        Assert.StartsWith("wall-axis #11 3 1600>" + Mm(limit) + " @",
            RoomMergePair.GetPairWallDistanceRejection([near], [withinSpan], North, UnitManager.MmToFoot(-100), frameTraceId: 10, itemTraceId: 11));
    }

    [Fact]
    public void RejectionNamesTheWallEndPointsInMillimeters()
    {
        PlanWallAxes.Axis wall = new(new XYZ(UnitManager.MmToFoot(1000), UnitManager.MmToFoot(-3000), 0), new XYZ(1, 0, 0), UnitManager.MmToFoot(2000), 0, HostId: 5);

        string? rejection = RoomMergePair.GetPairWallDistanceRejection([wall], [], North, newPerp: 0, frameTraceId: 7, itemTraceId: 8);

        Assert.Equal("wall-axis #7 5 3000>1500 @(1000,-3000)-(3000,-3000)", rejection);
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
    public void OpposingNormalsKeepUniformOwnWallLimit()
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.Axis wall = Wall(0, hostId: 4);
        double atLimit = UnitManager.MmToFoot(limit);
        double beyondLimit = UnitManager.MmToFoot(limit + 1);

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([wall], [], North, atLimit, frameTraceId: 3, itemTraceId: 4));
        Assert.StartsWith("wall-axis #3 4 " + Gap(beyondLimit) + ">" + Mm(limit) + " @",
            RoomMergePair.GetPairWallDistanceRejection([wall], [], North, beyondLimit, frameTraceId: 3, itemTraceId: 4));
    }

    [Fact]
    public void PerpendicularOwnWallBlocksWhenBeyondLimit()
    {
        PlanWallAxes.Axis end = new(new XYZ(0, 0, 0), new XYZ(0, 1, 0), 10, 0, HostId: 8);

        Assert.StartsWith("wall-axis #1 8 " + Gap(UnitManager.MmToFoot(149352)) + ">1500 @",
            RoomMergePair.GetPairWallDistanceRejection([end], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([end], [], North, newPerp: 5, frameTraceId: 1, itemTraceId: 2));
        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([], [], North, newPerp: 500, frameTraceId: 1, itemTraceId: 2));
    }

    [Theory]
    [InlineData(-800, 800, false)]
    [InlineData(-750, 750, false)]
    [InlineData(800, 1400, false)]
    [InlineData(-800, 1600, true)]
    public void WallsOnBothSidesAreMeasuredSeparatelyWithoutWallToWallSpan(double firstWallMm, double secondWallMm, bool expectedRejected)
    {
        string? rejection = RoomMergePair.GetPairWallDistanceRejection(
            [Wall(firstWallMm, hostId: 1)],
            [Wall(secondWallMm, hostId: 2)],
            North,
            newPerp: 0,
            frameTraceId: 10,
            itemTraceId: 11);

        Assert.Equal(expectedRejected, rejection is not null);
        if (expectedRejected)
        {
            Assert.Contains("1600>" + Mm(DimensionThresholds.OwnWallMaxMm), rejection);
        }
    }

    [Fact]
    public void WallsOnOppositeSidesDoNotTriggerSpanRejection()
    {
        PlanWallAxes.Axis perp = new(
            new XYZ(UnitManager.MmToFoot(1000), UnitManager.MmToFoot(-1910), 0),
            XYZ.BasisY,
            UnitManager.MmToFoot(1000),
            0,
            HostId: 1);
        PlanWallAxes.Axis parallel = Wall(900, hostId: 2);

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([perp], [parallel], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11));

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([Wall(-910, hostId: 1)], [parallel], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11));
    }

    private static string? PlacementSegment(PlanWallAxes.Axis[] frame, PlanWallAxes.Axis[] item)
    {
        DimLine line = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(3000), 0, [])
        {
            OpposingParents = [new([.. frame.Select(w => w.HostId)], [.. item.Select(w => w.HostId)])],
        };
        return RoomMergePair.GetPlacementWallRejection(line, [.. frame, .. item]);
    }

    [Theory]
    [InlineData(1300, true)] // faces 1100 (+) and 1200 (−): 100 mm segment
    [InlineData(1700, false)] // exactly 500 mm holds
    [InlineData(1000, false)] // aligned faces are one reference
    public void OppositeSidePerpendicularWallsOfTheTwoLinesNeedFiveHundredMillimetreSegment(double itemWallXMm, bool expectedRejected)
    {
        PlanWallAxes.Axis frameWall = PerpendicularWall(1000, fromYMm: 100, hostId: 1);
        PlanWallAxes.Axis itemWall = PerpendicularWall(itemWallXMm, fromYMm: -1100, hostId: 2);

        string? rejection = PlacementSegment([frameWall], [itemWall]);

        Assert.Equal(expectedRejected, rejection is not null);
        if (expectedRejected)
        {
            Assert.Equal("side-segment 1/2 100<500", rejection);
        }

        // The same walls inside one line are not blamed on the merge.
        Assert.Null(PlacementSegment([frameWall, itemWall], []));
    }

    [Fact]
    public void OnlyNeighbouringFacesFormTheOppositeSideSegment()
    {
        // Frame face 1100 (+), item faces 1200/1400 (+), item face 1500 (−): frame 1100 and item 1500 are 400 mm apart
        // but not neighbours in the chain; the 100 mm segment 1400–1500 lies within the item line and is not blamed on the merge.
        PlanWallAxes.Axis frameWall = PerpendicularWall(1000, fromYMm: 100, hostId: 1);
        PlanWallAxes.Axis itemSameSide = PerpendicularWall(1300, fromYMm: 100, hostId: 2);
        PlanWallAxes.Axis itemOpposite = PerpendicularWall(1600, fromYMm: -1100, hostId: 3);

        Assert.Null(PlacementSegment([frameWall], [itemSameSide, itemOpposite]));
    }

    [Theory]
    [InlineData(1500, false, false)]
    [InlineData(-1600, false, false)]
    [InlineData(1600, true, true)] // far auxiliary, as before
    [InlineData(900, true, false)]
    public void OnlyFarAuxiliaryIdsAreFilteredDuringDuplicateTransfer(double wallMm, bool auxiliary, bool expectedFar)
    {
        ILookup<long, PlanWallAxes.Axis> axes = new[] { Wall(wallMm, hostId: 7) with { IsAuxiliary = auxiliary } }.ToLookup(static wall => wall.HostId);
        DimLine receiver = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(3000), 0, []);

        Assert.Equal(expectedFar, PlanWallAxes.IsFarAuxiliaryHost(axes, 7, receiver));
    }

    [Fact]
    public void AuxiliaryAndAxisCrossingWallsTakeNoPartInTheSideSegment()
    {
        PlanWallAxes.Axis frameWall = PerpendicularWall(1000, fromYMm: 100, hostId: 1);
        PlanWallAxes.Axis auxiliary = PerpendicularWall(1300, fromYMm: -1100, hostId: 2) with { IsAuxiliary = true };
        PlanWallAxes.Axis crossing = PerpendicularWall(1300, fromYMm: -500, hostId: 3);

        Assert.Null(PlacementSegment([frameWall], [auxiliary]));
        Assert.Null(PlacementSegment([frameWall], [crossing]));
    }

    [Fact]
    public void AuxiliaryWallsDoNotRejectPairAndAreRemovedWhenBeyondLimit()
    {
        PlanWallAxes.Axis auxFar = Wall(1600, hostId: 1) with { IsAuxiliary = true };
        PlanWallAxes.Axis auxOpposite = Wall(-900, hostId: 2) with { IsAuxiliary = true };
        PlanWallAxes.Axis mainNear = Wall(900, hostId: 3);

        Assert.Null(RoomMergePair.GetPairWallDistanceRejection([auxFar], [auxOpposite, mainNear], North, newPerp: 0, frameTraceId: 10, itemTraceId: 11));

        PlanWallAxes.Axis auxAtLimit = Wall(1500, hostId: 4) with { IsAuxiliary = true };
        PlanWallAxes.Axis mainFar = Wall(2000, hostId: 5);
        ILookup<long, PlanWallAxes.Axis> own = new[] { auxFar, auxAtLimit, mainFar }.ToLookup(static wall => wall.HostId);
        DimLine line = new(XYZ.BasisX, North, 0, UnitManager.MmToFoot(3000), 0, [])
        {
            OwnBoundaryElementIds = [new ElementId(1), new ElementId(4)],
            Adopted = new Dictionary<long, string> { [5] = "corner" },
            ElementWeights = new Dictionary<long, BoundaryWeightVote>
            {
                [1] = new(BoundaryWeight.Auxiliary, "aux"),
                [4] = new(BoundaryWeight.Auxiliary, "aux"),
                [5] = new(BoundaryWeight.Brickwork, "brick"),
            },
            DimensionElementIds = [1, 4, 5],
        };

        DimLine cleaned = line.WithoutFarAuxiliaryWalls(own);

        Assert.Equal([4L], cleaned.OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw));
        Assert.Equal([5L], cleaned.Adopted.Keys);
        Assert.Equal([4L, 5L], cleaned.ElementWeights.Keys.OrderBy(static id => id));
        Assert.Equal([4L, 5L], cleaned.DimensionElementIds);
    }

    [Fact]
    public void SearchIntersectsWallLimitsAndStartsAtTheirCentre()
    {
        DimLine a = MergeAxisScoreTests.Line(1, 3951);
        DimLine b = MergeAxisScoreTests.Line(2, 5610.75);
        var pair = MergeFrame.Create(a, b);
        PlanWallAxes.Axis[] walls = [Wall(3210, 1), Wall(4960, 2), Wall(9000, 1) with { IsAuxiliary = true }];
        var range = RoomMergePair.FindWallRange(pair, walls.ToLookup(w => w.HostId));
        Assert.True(range.HasValue);
        Assert.Equal(3951, UnitManager.FootToMm(range.Value.Low), 5);
        Assert.Equal(4710, UnitManager.FootToMm(range.Value.High), 5);
        Assert.Equal(4085, UnitManager.FootToMm(range.Value.Candidates().First()), 5);
    }

    [Fact]
    public void SearchFindsNarrowIntervalBetweenParentsWhenEveryStandardAxisMisses()
    {
        var pair = MergeFrame.Create(MergeAxisScoreTests.Line(1, 0), MergeAxisScoreTests.Line(2, 1000));
        PlanWallAxes.Axis[] walls = [Wall(-1160, 1), Wall(1839, 2)];
        var range = RoomMergePair.FindWallRange(pair, walls.ToLookup(w => w.HostId));
        Assert.True(range.HasValue);
        Assert.Equal(339.5, UnitManager.FootToMm(range.Value.Candidates().First()), 5);
        Assert.DoesNotContain(RoomMergePair.EnumeratePlanAxisOffsets(pair), range.Value.Contains);
    }

    [Fact]
    public void MergeAcrossRoomsKeepsPreferredAxisWhenEveryWallIsWithinLimit()
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = MergeAxisScoreTests.Line(1, 3951);
        DimLine second = MergeAxisScoreTests.Line(2, 5610.75) with { AlongMin = UnitManager.MmToFoot(1000), AlongMax = UnitManager.MmToFoot(2000) };
        PlanWallAxes.Axis[] own = [Wall(3210, 1), Wall(4960, 2)];
        var context = MergeAxisScoreTests.Context(new DimensionReferenceCounter(), own: own);
        DimLine merged = Assert.Single(RoomLineMerger.MergeAcrossRooms([first, second], context));
        Assert.Equal(3951, UnitManager.FootToMm(merged.PerpOffset * merged.ShiftNormal.Y), 5);
    }

    [Theory]
    [InlineData(-1600, 1600, 2)]
    [InlineData(-800, 800, 1)]
    [InlineData(-750, 750, 1)]
    public void MergeAcrossRoomsRejectsPairOnlyWhenAnOwnWallIsBeyondLimit(double firstWallMm, double secondWallMm, int expectedCount)
    {
        using var pairMin = new PairMinScoreScope(lineMin: -100, pairMin: -100);
        DimLine first = MergeAxisScoreTests.Line(1, -100);
        DimLine second = MergeAxisScoreTests.Line(2, 100) with { AlongMin = UnitManager.MmToFoot(1000), AlongMax = UnitManager.MmToFoot(2000) };
        PlanWallAxes.Axis[] own = [Wall(firstWallMm, hostId: 1), Wall(secondWallMm, hostId: 2)];

        List<DimLine> result = RoomLineMerger.MergeAcrossRooms([first, second], MergeAxisScoreTests.Context(new DimensionReferenceCounter(), own: own));
        Assert.Equal(expectedCount, result.Count);
    }

    private static PlanWallAxes.Axis Wall(double yMm, long hostId) =>
        new(new XYZ(0, UnitManager.MmToFoot(yMm), 0), new XYZ(1, 0, 0), 10, 0, hostId);

    // A 200 mm thick wall across the line, 1000 mm long in +Y from fromYMm.
    private static PlanWallAxes.Axis PerpendicularWall(double xMm, double fromYMm, long hostId) =>
        new(new XYZ(UnitManager.MmToFoot(xMm), UnitManager.MmToFoot(fromYMm), 0), XYZ.BasisY, UnitManager.MmToFoot(1000), UnitManager.MmToFoot(100), hostId);

    private static string Gap(double feet) =>
        UnitManager.FootToWholeMm(Math.Abs(feet)).ToString("0", CultureInfo.InvariantCulture);

    private static string Mm(double mm) => mm.ToString("0", CultureInfo.InvariantCulture);
}
