using AutoDimensionModule.Services.TextLayout;
using Autodesk.Revit.DB;
using Xunit;

namespace AutoDimensionModule.Tests;

public class TextLayoutShortGroupsTests
{
    private static readonly XYZ Right = new(1, 0, 0);

    [Fact]
    public void PlacementOrderLongThenTerminalThenRow()
    {
        var segments = new[]
        {
            new TextLayoutSegment(5, new XYZ(0, 0, 0)),
            new TextLayoutSegment(50, new XYZ(40, 0, 0)),
            new TextLayoutSegment(5, new XYZ(50, 0, 0)),
            new TextLayoutSegment(5, new XYZ(55, 0, 0)),
            new TextLayoutSegment(50, new XYZ(90, 0, 0)),
            new TextLayoutSegment(5, new XYZ(100, 0, 0)),
        };

        (_, int[] order) = TextLayoutShortGroups.BuildPlacementPlan(segments, Right, width: 10);

        Assert.Equal([1, 4, 0, 5, 2, 3], order);
    }

    [Fact]
    public void ShortRunSpreadsFromGroupCenter()
    {
        var segments = new[]
        {
            new TextLayoutSegment(50, new XYZ(0, 0, 0)),
            new TextLayoutSegment(5, new XYZ(40, 0, 0)),
            new TextLayoutSegment(5, new XYZ(50, 0, 0)),
            new TextLayoutSegment(50, new XYZ(90, 0, 0)),
        };

        (double[] shifts, _) = TextLayoutShortGroups.BuildPlacementPlan(segments, Right, width: 10);

        Assert.Equal(-5, shifts[1], precision: 9);
        Assert.Equal(5, shifts[2], precision: 9);
    }

    [Fact]
    public void LeftEndShortGroupSpreadsFromCenter()
    {
        var segments = new[]
        {
            new TextLayoutSegment(5, new XYZ(0, 0, 0)),
            new TextLayoutSegment(5, new XYZ(5, 0, 0)),
            new TextLayoutSegment(5, new XYZ(10, 0, 0)),
            new TextLayoutSegment(50, new XYZ(50, 0, 0)),
        };

        (double[] shifts, _) = TextLayoutShortGroups.BuildPlacementPlan(segments, Right, width: 10);

        Assert.Equal(-10, shifts[0], precision: 9);
        Assert.Equal(-5, shifts[1], precision: 9);
        Assert.Equal(10, shifts[2], precision: 9);
        Assert.Equal(0, shifts[3], precision: 9);
    }

    [Fact]
    public void LeftEndShortGroupFollowsAlongPolarity()
    {
        var segments = new[]
        {
            new TextLayoutSegment(5, new XYZ(0, 0, 0)),
            new TextLayoutSegment(5, new XYZ(5, 0, 0)),
            new TextLayoutSegment(5, new XYZ(10, 0, 0)),
            new TextLayoutSegment(50, new XYZ(50, 0, 0)),
        };

        (double[] shifts, _) = TextLayoutShortGroups.BuildPlacementPlan(segments, new XYZ(-1, 0, 0), width: 10);

        Assert.Equal(10, shifts[0], precision: 9);
        Assert.Equal(5, shifts[1], precision: 9);
        Assert.Equal(-10, shifts[2], precision: 9);
        Assert.Equal(0, shifts[3], precision: 9);
    }

    [Fact]
    public void RightEndShortGroupSpreadsFromCenter()
    {
        var segments = new[]
        {
            new TextLayoutSegment(50, new XYZ(0, 0, 0)),
            new TextLayoutSegment(5, new XYZ(40, 0, 0)),
            new TextLayoutSegment(5, new XYZ(45, 0, 0)),
            new TextLayoutSegment(5, new XYZ(50, 0, 0)),
        };

        (double[] shifts, _) = TextLayoutShortGroups.BuildPlacementPlan(segments, Right, width: 10);

        Assert.Equal(0, shifts[0], precision: 9);
        Assert.Equal(-10, shifts[1], precision: 9);
        Assert.Equal(5, shifts[2], precision: 9);
        Assert.Equal(10, shifts[3], precision: 9);
    }

    [Fact]
    public void SingleShortSegmentIsTerminal()
    {
        var segments = new[] { new TextLayoutSegment(5, new XYZ(0, 0, 0)) };

        (double[] shifts, int[] order) = TextLayoutShortGroups.BuildPlacementPlan(segments, Right, width: 10);

        Assert.Equal([0], order);
        Assert.Equal(0, shifts[0], precision: 9);
    }
}
