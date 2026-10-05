using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class LabelGeometryTests
{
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

    [Theory]
    [InlineData(1, 0, 2, 1, false)]
    [InlineData(0.5, 0, 1.5, 1, true)]
    [InlineData(0.2, 0.2, 0.8, 0.8, true)]
    [InlineData(0, 1.0005, 1, 2, false)]
    public void AxisFramesMatchBoxIntersects(double minX, double minY, double maxX, double maxY, bool expected)
    {
        var box = new XyBox(0, 0, 1, 1);
        var other = new XyBox(minX, minY, maxX, maxY);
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
        var box = new XyBox(minX, minY, maxX, maxY);
        var position = new LabelPoint((minX + maxX) * 0.5, (minY + maxY) * 0.5);
        return new LabelCandidate(position, LabelQuad.FromBox(box), position, position, position, false, 0, 0);
    }
}
