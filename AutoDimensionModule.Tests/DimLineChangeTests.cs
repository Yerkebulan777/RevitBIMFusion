using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineChangeTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-2)]
    public void ShiftBelowMinimumIsNotChanged(double mm) => Assert.False(DimLineChange.Large(mm));

    [Theory]
    [InlineData(3)]
    [InlineData(-3)]
    [InlineData(50)]
    public void ShiftAtOrAboveMinimumIsChanged(double mm) => Assert.True(DimLineChange.Large(mm));
}
