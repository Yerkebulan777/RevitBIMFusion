using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelGeometryTests
{
    [Fact]
    public void AxisAlignedDisjointQuadsDoNotOverlap()
    {
        LabelQuad high = LabelQuad.FromBox(new LabelBox(-1.5, 1.8, 1.5, 2.8));
        LabelQuad obstacle = LabelQuad.FromBox(new LabelBox(-3.6, -0.05, -0.4, 0.95));
        Assert.False(high.Overlaps(obstacle));
    }

    [Fact]
    public void TouchingExpandedBoxesAreNotConflicts()
    {
        LabelCandidate left = Box(0, 0, 1, 1);
        LabelCandidate right = Box(1, 0, 2, 1);
        Assert.False(left.Box.Intersects(right.Box));
        Assert.False(LabelGeometry.Conflicts(left, right));
    }

    [Fact]
    public void InteriorOverlapIsAConflict()
    {
        LabelCandidate left = Box(0, 0, 1, 1);
        LabelCandidate right = Box(0.5, 0, 1.5, 1);
        Assert.True(left.Box.Intersects(right.Box));
        Assert.True(LabelGeometry.Conflicts(left, right));
    }

    [Fact]
    public void ChainOrderUsesSheetOrderTolerance()
    {
        LabelCandidate earlier = Box(0, 0, 0.2, 0.2) with { ChainId = 1, Sequence = 0, AlongCoordinate = 0, OrderTolerance = 0.1 };
        LabelCandidate tooClose = Box(2, 0, 2.2, 0.2) with { ChainId = 1, Sequence = 1, AlongCoordinate = 0.05, OrderTolerance = 0.1 };
        LabelCandidate farEnough = tooClose with { AlongCoordinate = 0.1 };
        Assert.True(LabelGeometry.ViolatesChainOrder(earlier, tooClose));
        Assert.False(LabelGeometry.ViolatesChainOrder(earlier, farEnough));
    }

    [Fact]
    public void OrientedOverlapUsesQuadNotAabb()
    {
        LabelCandidate diamond = new(
            new LabelPoint(0, 0),
            new LabelBox(-1, -1, 1, 1),
            new LabelPoint(0, 0),
            new LabelPoint(0, 0),
            new LabelPoint(0, 0),
            false,
            0,
            0,
            0,
            0,
            Quad: new LabelQuad(new LabelPoint(-1, 0), new LabelPoint(0, 1), new LabelPoint(1, 0), new LabelPoint(0, -1)));
        LabelCandidate corner = Box(0.7, 0.7, 0.95, 0.95);
        Assert.True(diamond.Box.Intersects(corner.Box));
        Assert.False(LabelGeometry.Conflicts(diamond, corner));
    }

    [Fact]
    public void OrientedInteriorOverlapIsAConflict()
    {
        LabelCandidate diamond = new(
            new LabelPoint(0, 0),
            new LabelBox(-1, -1, 1, 1),
            new LabelPoint(0, 0),
            new LabelPoint(0, 0),
            new LabelPoint(0, 0),
            false,
            0,
            0,
            0,
            0,
            Quad: new LabelQuad(new LabelPoint(-1, 0), new LabelPoint(0, 1), new LabelPoint(1, 0), new LabelPoint(0, -1)));
        LabelCandidate inside = Box(-0.1, -0.1, 0.1, 0.1);
        Assert.True(LabelGeometry.Conflicts(diamond, inside));
    }

    private static LabelCandidate Box(double minX, double minY, double maxX, double maxY)
    {
        var box = new LabelBox(minX, minY, maxX, maxY);
        var position = new LabelPoint((minX + maxX) * 0.5, (minY + maxY) * 0.5);
        return new LabelCandidate(position, box, position, position, position, false, 0, 0, 0, 0);
    }
}
