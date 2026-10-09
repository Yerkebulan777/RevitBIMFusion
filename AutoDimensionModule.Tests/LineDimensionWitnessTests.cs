using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using Xunit;

namespace AutoDimensionModule.Tests;

public class LineDimensionWitnessTests
{
    private static readonly XYZ _alongX = new(1, 0, 0);

    // WitnessHost: Crossing=0, Along=1, Other=3.
    [Theory]
    [InlineData(0.0, 1)]
    [InlineData(0.49, 3)]
    [InlineData(90.0, 0)]
    [InlineData(89.51, 3)]
    [InlineData(45.0, 3)]
    [InlineData(3.0, 3)]
    public void ClassifyByAngleFromLineAxis(double angleDeg, int expectedKind)
    {
        double radians = angleDeg * Math.PI / 180.0;
        var wall = new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
        Assert.Equal((WitnessHost)expectedKind, LineDimensionWitness.Classify(_alongX, wall));
    }

    [Fact]
    public void OppositeDirectionIsAlong() => Assert.Equal(WitnessHost.Along, LineDimensionWitness.Classify(_alongX, new XYZ(-1, 0, 0)));

    [Fact]
    public void ZeroWallDirectionIsOther() => Assert.Equal(WitnessHost.Other, LineDimensionWitness.Classify(_alongX, new XYZ(0, 0, 0)));

    [Fact]
    public void ZeroLineDirectionIsOther() => Assert.Equal(WitnessHost.Other, LineDimensionWitness.Classify(new XYZ(0, 0, 0), _alongX));
}
