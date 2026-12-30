using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Planning;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RevitParallelToleranceTests
{
    [Fact]
    public void AngleInsideRevitToleranceIsParallel()
    {
        Assert.True(VectorHelper.IsParallel(Dir(54), Dir(54.05)));
        Assert.True(VectorHelper.IsParallel(Dir(54), Dir(54 + 180)));
        Assert.Equal(WitnessHost.Along, LineDimensionWitness.ClassifyHostDirection(Dir(54), Dir(54.05)));
    }

    [Fact]
    public void MeanDirectionBisectsThePair()
    {
        XYZ mean = VectorHelper.MeanDirection(Dir(54), Dir(54.05));
        double degrees = Math.Atan2(mean.Y, mean.X) * 180.0 / Math.PI;

        Assert.Equal(54.025, degrees, 3);
        Assert.True(VectorHelper.MeanDirection(Dir(54), Dir(54 + 180)).IsAlmostEqualTo(Dir(54)));
    }

    [Fact]
    public void AngleOutsideRevitToleranceIsNotParallel()
    {
        Assert.False(VectorHelper.IsParallel(Dir(54), Dir(54.2)));
        Assert.Equal(WitnessHost.Other, LineDimensionWitness.ClassifyHostDirection(Dir(54), Dir(54.2)));
    }

    private static XYZ Dir(double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new XYZ(Math.Cos(radians), Math.Sin(radians), 0);
    }
}
