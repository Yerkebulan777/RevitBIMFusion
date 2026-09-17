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
        Assert.True(LabelGeometry.SegmentHitsBox(raised.Origin, raised.Elbow, fit.Box));
        Assert.False(LabelGeometry.Conflicts(fit, raised));
    }

    private static LabelCandidate Box(double minX, double minY, double maxX, double maxY)
    {
        var box = new LabelBox(minX, minY, maxX, maxY);
        var position = new LabelPoint((minX + maxX) * 0.5, (minY + maxY) * 0.5);
        return new LabelCandidate(position, box, position, position, position, false, 0, 0);
    }
}
