using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelGeometryTests
{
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
    public void LeaderStemThroughNeighborBoxIsNotAConflictWhenBoxesDoNotOverlap()
    {
        LabelCandidate fit = Box(1, 0, 6, 1);
        LabelCandidate raised = Box(0.7, 1, 5.6, 2) with
        {
            HasLeader = true,
            Origin = new LabelPoint(8, 0),
            Elbow = new LabelPoint(5.6, 1),
            End = new LabelPoint(0.7, 1),
        };
        Assert.False(fit.Box.Intersects(raised.Box));
        Assert.False(LabelGeometry.Conflicts(fit, raised));
    }

    [Fact]
    public void ParallelDiagonalFramesWithOverlappingBoundsDoNotConflict()
    {
        double s = Math.Sqrt(0.5);
        var axis = new LabelPoint(s, s);
        var first = new LabelQuad(new LabelPoint(0, 0), axis, 3, 0.5);
        var second = new LabelQuad(first.Up * 1.2, axis, 3, 0.5);
        Assert.True(first.Bounds.Intersects(second.Bounds));
        Assert.False(first.Intersects(second));
        Assert.True(first.Intersects(second with { Center = first.Up * 0.8 }));
    }

    [Fact]
    public void DiagonalFrameMissesAxisBoxInItsBoundsCorner()
    {
        double s = Math.Sqrt(0.5);
        var frame = new LabelQuad(new LabelPoint(0, 0), new LabelPoint(s, s), 3, 0.5);
        var corner = LabelQuad.FromBox(new LabelBox(1.2, -2.2, 2.2, -1.2));
        Assert.True(frame.Bounds.Intersects(corner.Bounds));
        Assert.False(frame.Intersects(corner));
    }

    [Theory]
    [InlineData(1, 0, 2, 1, false)]
    [InlineData(0.5, 0, 1.5, 1, true)]
    [InlineData(0.2, 0.2, 0.8, 0.8, true)]
    [InlineData(0, 1.0005, 1, 2, false)]
    public void AxisFramesMatchBoxIntersects(double minX, double minY, double maxX, double maxY, bool expected)
    {
        var box = new LabelBox(0, 0, 1, 1);
        var other = new LabelBox(minX, minY, maxX, maxY);
        Assert.Equal(expected, box.Intersects(other));
        Assert.Equal(expected, LabelQuad.FromBox(box).Intersects(LabelQuad.FromBox(other)));
    }

    [Fact]
    public void DiagonalCandidateFrameFollowsDimensionAxis()
    {
        double s = Math.Sqrt(0.5);
        var origin = new LabelPoint(0, 0);
        var label = new LayoutLabel(0, 0, 0, 10, origin, origin, new LabelPoint(s, -s), new LabelPoint(s, s), 3, 1, 0.1);
        LabelQuad frame = LabelCandidates.Default(label).Frame;
        Assert.Equal(label.Along, frame.Axis);
        Assert.Equal(1.5, frame.HalfWidth, 9);
        Assert.Equal(0.5, frame.HalfHeight, 9);
        Assert.Equal(0.4, (frame.Center - origin).Dot(frame.Up), 9);
        Assert.Equal(0, (frame.Center - origin).Dot(frame.Axis), 9);
    }

    private static LabelCandidate Box(double minX, double minY, double maxX, double maxY)
    {
        var box = new LabelBox(minX, minY, maxX, maxY);
        var position = new LabelPoint((minX + maxX) * 0.5, (minY + maxY) * 0.5);
        return new LabelCandidate(position, LabelQuad.FromBox(box), position, position, position, false, 0, 0);
    }
}
