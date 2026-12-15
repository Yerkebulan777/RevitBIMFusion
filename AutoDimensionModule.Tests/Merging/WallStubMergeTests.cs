using Autodesk.Revit.DB;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class WallStubMergeTests
{
    private static readonly double MaxLength = UnitManager.MmToFoot(1500);
    private static readonly double Tolerance = UnitManager.MmToFoot(5);

    [Fact]
    public void ShortWallEndToEndIsDroppedAndTheLongerOneExtended()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 3000), Wall(2, 3002, 4000));

        Assert.Equal(1, plan.Removed[2]);
        AssertSpan(plan.Keepers[1], 0, 4000);
        Assert.Equal([2L], plan.Keepers[1].Absorbed);
    }

    [Fact]
    public void ShortWallBeforeTheStartExtendsBackwards()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 3000), Wall(2, -1000, 0));

        AssertSpan(plan.Keepers[1], -1000, 3000);
    }

    [Fact]
    public void ShortWallsOnBothEndsAreBothTakenOver()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 3000), Wall(2, 3000, 4000), Wall(3, -500, 0));

        AssertSpan(plan.Keepers[1], -500, 4000);
        Assert.Equal(1, plan.Removed[2]);
        Assert.Equal(1, plan.Removed[3]);
    }

    [Theory]
    [InlineData(3010, 4000, 0, false, 100)]
    [InlineData(3000, 4000, 10, false, 100)]
    [InlineData(3000, 4600, 0, false, 100)]
    [InlineData(3000, 4000, 0, true, 100)]
    [InlineData(3000, 4000, 0, false, 106)]
    public void NothingMergesWithAGapAnOffsetALongWallAnOpeningOrAnotherThickness(
        double from, double to, double offsetMm, bool hasOpenings, double widthMm)
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 3000), Wall(2, from, to, offsetMm, hasOpenings, widthMm));

        Assert.Empty(plan.Removed);
        Assert.Empty(plan.Keepers);
    }

    [Fact]
    public void ShortWallWithOpeningsStaysAndTheShortWallWithoutOpeningsGoes()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 1000, hasOpenings: true), Wall(2, 1000, 2000));

        Assert.Equal(1, plan.Removed[2]);
        AssertSpan(plan.Keepers[1], 0, 2000);
    }

    [Fact]
    public void DifferentTypesMergeWhenThicknessesMatchWithinTheTolerance()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 3000, widthMm: 100), Wall(2, 3000, 4000, widthMm: 104));

        Assert.Equal(1, plan.Removed[2]);
    }

    [Fact]
    public void StubsInARowJoinTheLongWallNotEachOther()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 1000), Wall(2, 1000, 2000), Wall(3, 2000, 5000));

        Assert.Equal(3, plan.Removed[1]);
        Assert.Equal(3, plan.Removed[2]);
        AssertSpan(plan.Keepers[3], 0, 5000);
    }

    [Fact]
    public void MergedWallCountsUnderTheKeptIdAndListsItsRealWalls()
    {
        WallStubMerge.Plan plan = Find(Wall(1, 0, 3000), Wall(2, 3000, 4000), Wall(3, 9000, 9500));

        Assert.Equal(1, plan.KeeperOf(2));
        Assert.Equal(1, plan.KeeperOf(1));
        Assert.Equal(3, plan.KeeperOf(3));
        Assert.Equal([1L, 2L], plan.Members(1));
        Assert.Equal([3L], plan.Members(3));
    }

    [Fact]
    public void OnlyEndFacesAtTheJointAreJointFaces()
    {
        WallStubMerge.Keeper keeper = Find(Wall(1, 0, 3000), Wall(2, 3000, 4000)).Keepers[1];
        XYZ alongAxis = new(1, 0, 0);
        XYZ across = new(0, 1, 0);

        Assert.All(keeper.Joints, static joint => Assert.Equal(3000, UnitManager.FootToWholeMm(joint.X)));
        Assert.True(WallStubMerge.IsJointFace(alongAxis, Point(3000, 50), keeper, Tolerance));
        Assert.True(WallStubMerge.IsJointFace(alongAxis.Negate(), Point(3002, -50), keeper, Tolerance));
        Assert.False(WallStubMerge.IsJointFace(alongAxis, Point(4000, 0), keeper, Tolerance));
        Assert.False(WallStubMerge.IsJointFace(alongAxis.Negate(), Point(0, 0), keeper, Tolerance));
        Assert.False(WallStubMerge.IsJointFace(across, Point(3000, 50), keeper, Tolerance));
    }

    private static XYZ Point(double xMm, double yMm) => new(UnitManager.MmToFoot(xMm), UnitManager.MmToFoot(yMm), UnitManager.MmToFoot(1200));

    private static WallStubMerge.Plan Find(params WallStubMerge.Segment[] walls) => WallStubMerge.Find(walls, MaxLength, Tolerance);

    private static WallStubMerge.Segment Wall(long id, double fromMm, double toMm, double offsetMm = 0, bool hasOpenings = false, double widthMm = 100)
        => new(
            id,
            UnitManager.MmToFoot(widthMm),
            new XYZ(UnitManager.MmToFoot(fromMm), UnitManager.MmToFoot(offsetMm), 0),
            new XYZ(UnitManager.MmToFoot(toMm), UnitManager.MmToFoot(offsetMm), 0),
            hasOpenings);

    private static void AssertSpan(WallStubMerge.Keeper keeper, double fromMm, double toMm)
    {
        Assert.Equal(fromMm, UnitManager.FootToWholeMm(Math.Min(keeper.Start.X, keeper.End.X)));
        Assert.Equal(toMm, UnitManager.FootToWholeMm(Math.Max(keeper.Start.X, keeper.End.X)));
    }
}
