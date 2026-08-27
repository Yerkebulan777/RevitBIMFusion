using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionClassSpansTests
{
    private static readonly TopologyPoint Origin = new(0, 0);
    private static readonly TopologyPoint Right = new(1, 0);

    [Fact]
    public void ConsecutiveShortsMergeIntoOneSpanLongsStaySeparate()
    {
        IReadOnlyList<DimensionClassSpan> spans = DimensionClassSpans.Collect(
            Origin,
            Right,
            [
                new DimensionTextLayoutSegment(0, 5, new TopologyPoint(0, 0)),
                new DimensionTextLayoutSegment(1, 5, new TopologyPoint(10, 0)),
                new DimensionTextLayoutSegment(2, 20, new TopologyPoint(25, 0)),
                new DimensionTextLayoutSegment(3, 5, new TopologyPoint(40, 0)),
            ],
            width: 10);

        Assert.Equal(3, spans.Count);
        Assert.True(spans[0].IsShort);
        Assert.Equal(new TopologyPoint(-2.5, 0), spans[0].Start);
        Assert.Equal(new TopologyPoint(12.5, 0), spans[0].End);
        Assert.False(spans[1].IsShort);
        Assert.Equal(new TopologyPoint(15, 0), spans[1].Start);
        Assert.Equal(new TopologyPoint(35, 0), spans[1].End);
        Assert.True(spans[2].IsShort);
        Assert.Equal(new TopologyPoint(37.5, 0), spans[2].Start);
        Assert.Equal(new TopologyPoint(42.5, 0), spans[2].End);
    }

    [Fact]
    public void AdjacentLongsStaySeparate()
    {
        IReadOnlyList<DimensionClassSpan> spans = DimensionClassSpans.Collect(
            Origin,
            Right,
            [
                new DimensionTextLayoutSegment(0, 20, new TopologyPoint(0, 0)),
                new DimensionTextLayoutSegment(1, 20, new TopologyPoint(20, 0)),
            ],
            width: 10);

        Assert.Equal(2, spans.Count);
        Assert.False(spans[0].IsShort);
        Assert.False(spans[1].IsShort);
        Assert.Equal(new TopologyPoint(-10, 0), spans[0].Start);
        Assert.Equal(new TopologyPoint(10, 0), spans[0].End);
        Assert.Equal(new TopologyPoint(10, 0), spans[1].Start);
        Assert.Equal(new TopologyPoint(30, 0), spans[1].End);
    }

    [Fact]
    public void CenterOffTheLineProjectsOntoTheDimensionLine()
    {
        IReadOnlyList<DimensionClassSpan> spans = DimensionClassSpans.Collect(
            Origin,
            Right,
            [new DimensionTextLayoutSegment(0, 10, new TopologyPoint(10, 3))],
            width: 8);

        Assert.False(Assert.Single(spans).IsShort);
        Assert.Equal(new TopologyPoint(5, 0), spans[0].Start);
        Assert.Equal(new TopologyPoint(15, 0), spans[0].End);
    }

    [Fact]
    public void EmptySegmentsYieldNoSpans()
    {
        Assert.Empty(DimensionClassSpans.Collect(Origin, Right, [], width: 10));
    }
}
