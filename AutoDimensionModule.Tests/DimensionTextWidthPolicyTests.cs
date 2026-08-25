using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionTextWidthPolicyTests
{
    [Theory]
    [InlineData("100")]
    [InlineData("999")]
    public void ResolveUsesMeasuredWidthForThreeDigitNumbers(string value)
    {
        double width = DimensionTextWidthPolicy.Resolve(value, estimatedWidth: 0.8, measuredThreeDigitWidth: 1.2);

        Assert.Equal(1.2, width, precision: 9);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("50")]
    [InlineData("1000")]
    [InlineData("A10")]
    public void ResolveKeepsEstimatedWidthForOtherLabels(string? value)
    {
        double width = DimensionTextWidthPolicy.Resolve(value, estimatedWidth: 0.8, measuredThreeDigitWidth: 1.2);

        Assert.Equal(0.8, width, precision: 9);
    }
}
