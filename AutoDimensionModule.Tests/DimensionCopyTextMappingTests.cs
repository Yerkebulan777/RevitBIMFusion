using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCopyTextMappingTests
{
    [Fact]
    public void ShiftedWitnessDoesNotMapHundredAndTwoHundredToSameSegment()
    {
        // Из лога 7605755: Origin 200 и 100 лежат по одну сторону приближённой границы 13150 мм.
        int[] intervals = DimensionCopyGeometry.TextIntervals([12850, 13150, 13200], [12975, 13125]);

        Assert.Equal([0, 1], intervals);
    }

    [Fact]
    public void RevitSegmentEnumerationOrderDoesNotChangeSpatialMapping()
    {
        int[] intervals = DimensionCopyGeometry.TextIntervals([12850, 13150, 13200], [13125, 12975]);

        Assert.Equal([1, 0], intervals);
    }

    [Fact]
    public void SourceAndCopyEachReceiveEveryIntervalExactlyOnce()
    {
        int[] source = DimensionCopyGeometry.TextIntervals([0, 1100, 1200, 2200], [1050, 550, 1650]);
        int[] target = DimensionCopyGeometry.TextIntervals([0, 1000, 1100, 2100], [1600, 500, 1050]);

        Assert.Equal([1, 0, 2], source);
        Assert.Equal([2, 0, 1], target);
    }

    [Fact]
    public void MissingSegmentRejectsMapping()
        => Assert.Empty(DimensionCopyGeometry.TextIntervals([0, 1000, 1100], [500]));

    [Theory]
    [InlineData(500)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void IndistinguishableOrUnreadableOriginsRejectMapping(double secondOrigin)
        => Assert.Empty(DimensionCopyGeometry.TextIntervals([0, 1000, 1100], [500, secondOrigin]));
}