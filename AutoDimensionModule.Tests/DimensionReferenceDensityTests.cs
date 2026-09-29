using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionReferenceDensityTests
{
    [Fact]
    public void CountsReferencesPerMetre() =>
        Assert.Equal(0.5, DimensionReferenceDensity.PerMetre(3, 6000));

    [Fact]
    public void ShortLineKeepsRealDensity() =>
        Assert.Equal(2, DimensionReferenceDensity.PerMetre(1, 500));

    [Fact]
    public void ZeroLengthGivesZero() =>
        Assert.Equal(0, DimensionReferenceDensity.PerMetre(1, 0));

    [Fact]
    public void ZeroReferencesGiveZero() =>
        Assert.Equal(0, DimensionReferenceDensity.PerMetre(0, 3000));
}
