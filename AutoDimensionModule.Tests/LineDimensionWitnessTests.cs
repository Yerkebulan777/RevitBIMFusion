using AutoDimensionModule.Services;
using Xunit;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public class LineDimensionWitnessTests
{
    private static readonly XYZ AlongX = new(1, 0, 0);

    [Theory]
    [InlineData(0.0, 0)]
    [InlineData(0.49, 2)]
    [InlineData(90.0, 1)]
    [InlineData(89.51, 2)]
    [InlineData(45.0, 2)]
    [InlineData(3.0, 2)]
    public void ClassifyByAngleFromLineAxis(double angleDeg, int expectedKind)
    {
        double radians = angleDeg * Math.PI / 180.0;
        var wall = new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
        Assert.Equal((LineDimensionWitnessKind)expectedKind, LineDimensionWitness.Classify(AlongX, wall));
    }

    [Fact]
    public void OppositeDirectionIsAlong() => Assert.Equal(LineDimensionWitnessKind.Along, LineDimensionWitness.Classify(AlongX, new XYZ(-1, 0, 0)));

    [Fact]
    public void ZeroWallDirectionIsSkew() => Assert.Equal(LineDimensionWitnessKind.Skew, LineDimensionWitness.Classify(AlongX, new XYZ(0, 0, 0)));

    [Fact]
    public void ZeroLineDirectionIsSkew() => Assert.Equal(LineDimensionWitnessKind.Skew, LineDimensionWitness.Classify(new XYZ(0, 0, 0), AlongX));
}
