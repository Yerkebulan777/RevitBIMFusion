using AutoDimensionModule.Services;
using Xunit;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Tests;

public class PlanHostObstaclePolicyTests
{
    [Theory]
    [InlineData(1, 0, 1, 0, true)]
    [InlineData(1, 0, 0, 1, true)]
    [InlineData(1, 0, 1, 1, false)]
    [InlineData(1, 0, 0, 0, false)]
    public void HostParticipatesOnlyWhenParallelOrPerpendicular(
        double dimensionX, double dimensionY, double wallX, double wallY, bool expected)
    {
        bool included = LineDimensionWitness.IncludesHost(
            new XYZ(dimensionX, dimensionY, 0),
            new XYZ(wallX, wallY, 0));

        Assert.Equal(expected, included);
    }

    [Fact]
    public void DiagonalColumnDoesNotMatchHorizontalDimension()
    {
        var dimension = new XYZ(1, 0, 0);
        double s = Math.Sqrt(0.5);

        bool included = LineDimensionWitness.IncludesHost(dimension, new XYZ(s, s, 0))
            || LineDimensionWitness.IncludesHost(dimension, new XYZ(-s, s, 0));

        Assert.False(included);
    }
}
