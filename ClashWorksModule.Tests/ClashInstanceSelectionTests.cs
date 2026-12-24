using ClashWorksModule.Core;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashInstanceSelectionTests
{
    private const double ToleranceFeet = 50 / 304.8;
    private static readonly Box3D Origin = new(0, 0, 0, 0, 0, 0);

    [Fact]
    public void TiedPreferredCrossingsDoNotSelectCloserUnrelatedType()
    {
        (string, bool, double)[] near = [("other", false, 1), ("left", true, 2), ("right", true, 2)];
        Assert.Null(NearestClashInstance<string>.Substitute(near, new(_ => true, _ => false, _ => false), unusedType: false));
    }

    [Fact]
    public void DistantCrossingsOnBothSidesOfReportPointLeaveAGap()
    {
        Box3D left = new(-500, 0, 0, -301, 1, 1);
        Box3D right = new(301, 0, 0, 500, 1, 1);
        Assert.Equal(PointIntersection.Elsewhere, ClashSectionBoxMath.LocateIntersection(Origin, [left, right], 300));
    }

    [Fact]
    public void CrossingAtExactSearchBoundaryBlocksResolution()
    {
        Box3D edge = new(180, 240, 0, 200, 250, 1);
        Assert.Equal(PointIntersection.AtPoint, ClashSectionBoxMath.LocateIntersection(Origin, [edge], 300));
    }

    [Fact]
    public void MissingBoundsCannotProveThatTheZoneIsClear()
    {
        Box3D far = new(301, 0, 0, 500, 1, 1);
        Assert.Equal(PointIntersection.Unknown, ClashSectionBoxMath.LocateIntersection(Origin, [null, far], 300));
        Assert.Equal(PointIntersection.Clear, ClashSectionBoxMath.LocateIntersection(Origin, [], 300));
    }

    [Fact]
    public void SelectsValveOnReportedFloorAndRejectsAmbiguousOrDistantMatches()
    {
        var search = new NearestClashInstance<string>(ToleranceFeet);
        const double z = 34359 / 304.8;
        var point = new Box3D(0, 0, z, 0, 0, z);
        var valve = new Box3D(-0.1, -0.1, z - 0.1, 0.1, 1, z + 0.1);
        var below = valve with { MinZ = z - 11, MaxZ = z - 10 };

        Assert.Null(search.Match);
        search.Consider("below", point, below);
        Assert.Null(search.Match);
        search.Consider("valve", point, valve);
        Assert.Equal("valve", search.Match);
        search.Consider("duplicate", point, valve);
        Assert.Null(search.Match);
    }

    [Theory]
    [InlineData(0, 0.0000008, 0.0000016)]
    [InlineData(0.0000016, 0.0000008, 0)]
    [InlineData(0.0000008, 0, 0.0000016)]
    public void NearTiesAreAmbiguousInAnyOrder(double first, double second, double third)
    {
        var search = new NearestClashInstance<string>(ToleranceFeet);
        foreach (double gap in new[] { first, second, third })
        {
            var box = Origin with { MinX = gap, MaxX = 1 };
            search.Consider("valve", Origin, box);
        }
        Assert.Null(search.Match);
    }

    [Theory]
    [InlineData("far near", "near")]
    [InlineData("far", "far")]
    [InlineData("", null)]
    [InlineData("near twin", null)] // as near as each other
    [InlineData("twin far", "twin")] // the other twin does not pass
    public void TakesTheNearestThatPasses(string passing, string? expected)
    {
        (string, double)[] candidates = [("far", 3), ("near", 1), ("twin", 1)];
        List<string> asked = [];
        Assert.Equal(expected, NearestClashInstance<string>.NearestPassing(candidates, name =>
        {
            asked.Add(name);
            return passing.Split(' ').Contains(name);
        }));
        // The far one is tested only when nothing nearer passes.
        Assert.Equal(!passing.Contains("near") && !passing.Contains("twin"), asked.Contains("far"));
    }

    [Theory]
    [InlineData(true, "other")]
    [InlineData(false, "reported")]
    public void DifferentTypeCanReplaceReportedServiceWhenItCrossesAtPoint(bool crosses, string expected)
    {
        (string, bool, double)[] near = [("other", false, 1), ("reported", true, 2)];
        Assert.Equal(expected, NearestClashInstance<string>.Substitute(near,
            new(item => item == "other" && crosses, _ => true, _ => false), unusedType: false));
    }

    [Theory]
    [InlineData("valve pipe", "", "", "valve")] // an alike one that clashes wins over a nearer one
    [InlineData("duct", "pipe", "", "duct")] // a clashing one wins over a nearer clear one
    [InlineData("", "pipe", "", "pipe")] // nothing clashes: the clear one
    [InlineData("twin duct", "pipe", "", null)] // two clashing as near leave none to take
    [InlineData("", "", "", null)]
    [InlineData("", "duct", "pipe", "duct")] // a clear service wins over a nearer clear task
    [InlineData("", "", "valve", "valve")] // a clear task when no service stands clear
    [InlineData("", "twin duct", "pipe", null)] // two services as near: a task does not take their place
    public void SubstitutesAClearElementOnlyWhenNothingClashes(string clashing, string clear, string tasks, string? expected)
    {
        (string, bool, double)[] near = [("pipe", false, 1), ("valve", true, 3), ("twin", false, 2), ("duct", false, 2)];
        Assert.Equal(expected, NearestClashInstance<string>.Substitute(near,
            new(clashing.Split(' ').Contains, clear.Split(' ').Contains, tasks.Split(' ').Contains), unusedType: true));
    }

    [Fact]
    public void ComparesEachPlacementInItsOwnAxesAndAcceptsTheBoundary()
    {
        var search = new NearestClashInstance<string>(ToleranceFeet);
        var boundary = Origin with { MinX = ToleranceFeet, MaxX = 1 };
        var outside = boundary with { MinY = ToleranceFeet, MaxY = 1 };
        Assert.True(search.Consider("corner", Origin, outside) > ToleranceFeet);
        Assert.Null(search.Match);
        search.Consider("first", Origin, boundary);
        Assert.Equal("first", search.Match);
        search.Consider("second", Origin, boundary);
        Assert.Null(search.Match);
        var translated = new Box3D(10, 0, 0, 10, 0, 0);
        search.Consider("nearest", translated, translated);
        Assert.Equal("nearest", search.Match);
    }
}
