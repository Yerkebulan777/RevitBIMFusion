using AutoDimensionModule.Services.TextLayout;
using Autodesk.Revit.DB;
using Xunit;

namespace AutoDimensionModule.Tests;

public class TextLayoutShortGroupsTests
{
    private static readonly XYZ Right = new(1, 0, 0);

    private static (double[] AlongU, double[] AlongShifts, TextLayoutPlacementTier[] PlacementTiers) Plan(
        IReadOnlyList<TextLayoutSegment> segments,
        double width) =>
        TextLayoutShortGroups.Plan(segments, Right, width);

    [Fact]
    public void PlacementTiersOrderLongTerminalRow()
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

        (_, _, TextLayoutPlacementTier[] tiers) = Plan(segments, width: 10);

        Assert.Equal(TextLayoutPlacementTier.Terminal, tiers[0]);
        Assert.Equal(TextLayoutPlacementTier.Long, tiers[1]);
        Assert.Equal(TextLayoutPlacementTier.Row, tiers[2]);
        Assert.Equal(TextLayoutPlacementTier.Row, tiers[3]);
        Assert.Equal(TextLayoutPlacementTier.Long, tiers[4]);
        Assert.Equal(TextLayoutPlacementTier.Terminal, tiers[5]);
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

        (_, double[] shifts, _) = Plan(segments, width: 10);

        Assert.Equal(-5, shifts[1], precision: 9);
        Assert.Equal(5, shifts[2], precision: 9);
    }

    [Fact]
    public void LeftEndShortGroupShiftsOnlyTowardStart()
    {
        var segments = new[]
        {
            new TextLayoutSegment(5, new XYZ(0, 0, 0)),
            new TextLayoutSegment(5, new XYZ(5, 0, 0)),
            new TextLayoutSegment(5, new XYZ(10, 0, 0)),
            new TextLayoutSegment(50, new XYZ(50, 0, 0)),
        };

        (_, double[] shifts, _) = Plan(segments, width: 10);

        Assert.Equal(-10, shifts[0], precision: 9);
        Assert.Equal(-5, shifts[1], precision: 9);
        Assert.Equal(-10, shifts[2], precision: 9);
        Assert.Equal(0, shifts[3], precision: 9);
    }

    [Fact]
    public void RightEndShortGroupShiftsOnlyTowardEnd()
    {
        var segments = new[]
        {
            new TextLayoutSegment(50, new XYZ(0, 0, 0)),
            new TextLayoutSegment(5, new XYZ(40, 0, 0)),
            new TextLayoutSegment(5, new XYZ(45, 0, 0)),
            new TextLayoutSegment(5, new XYZ(50, 0, 0)),
        };

        (_, double[] shifts, _) = Plan(segments, width: 10);

        Assert.Equal(0, shifts[0], precision: 9);
        Assert.Equal(10, shifts[1], precision: 9);
        Assert.Equal(5, shifts[2], precision: 9);
        Assert.Equal(10, shifts[3], precision: 9);
    }
}
