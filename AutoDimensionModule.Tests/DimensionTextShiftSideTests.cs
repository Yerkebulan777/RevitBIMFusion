using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextShiftSideTests
{
    [Theory]
    [InlineData(0, 4, 0)]
    [InlineData(0, 4, 3)]
    public void ResolveMovesFirstSegmentTowardStart(int segmentIndex, int segmentCount, int precedingShiftCount)
    {
        DimensionTextShiftSide side = DimensionTextShiftSideResolver.Resolve(segmentIndex, segmentCount, precedingShiftCount);

        Assert.Equal(DimensionTextShiftSide.Start, side);
    }

    [Theory]
    [InlineData(3, 4, 0)]
    [InlineData(3, 4, 3)]
    public void ResolveMovesLastSegmentTowardEnd(int segmentIndex, int segmentCount, int precedingShiftCount)
    {
        DimensionTextShiftSide side = DimensionTextShiftSideResolver.Resolve(segmentIndex, segmentCount, precedingShiftCount);

        Assert.Equal(DimensionTextShiftSide.End, side);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 0)]
    public void ResolveAlternatesInnerSegmentsByEarlierShifts(int precedingShiftCount, int expected)
    {
        DimensionTextShiftSide side = DimensionTextShiftSideResolver.Resolve(segmentIndex: 1, segmentCount: 4, precedingShiftCount);

        Assert.Equal((DimensionTextShiftSide)expected, side);
    }
}
