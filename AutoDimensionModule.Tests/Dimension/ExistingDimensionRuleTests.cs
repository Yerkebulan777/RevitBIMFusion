using AutoDimensionModule.Pipeline;
using Xunit;

namespace AutoDimensionModule.Tests;

public class ExistingDimensionRuleTests
{
    [Theory]
    [InlineData(true, true, 5, 0, false)]
    [InlineData(false, true, 0, 3, true)]
    [InlineData(false, false, 3, 2, true)]
    [InlineData(false, false, 2, 2, false)]
    [InlineData(false, false, 0, 4, false)]
    public void KeepsOnlyForeignLockedOrMostlyGrid(bool marked, bool locked, int grid, int other, bool kept)
        => Assert.Equal(kept, ExistingDimensionRule.IsKept(marked, locked, grid, other));
}
