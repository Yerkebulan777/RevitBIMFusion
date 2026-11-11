using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class FaceToleranceTests
{
    [Theory]
    [InlineData(14, 1)]
    [InlineData(15, 0)]
    [InlineData(16, 0)]
    public void DuplicateFacesUseFifteenMillimetres(double distance, int expected)
    {
        FaceDuplicates.Placed[] first = [new(0, default)];
        FaceDuplicates.Placed[] second = [new(distance, default)];
        Assert.Equal(expected, FaceDuplicates.Count(first, second).Faces);
    }

    [Theory]
    [InlineData(44, 0)]
    [InlineData(45, 0)]
    [InlineData(46, -1)]
    [InlineData(-45, 0)]
    [InlineData(-46, -1)]
    public void CopyFacesUseTripleTolerance(double distance, int expected)
    {
        var witness = new CopyWitness(1, false, 0, 0, 1);
        var face = new CopyFacePlan(2, UnitManager.MmToFoot(distance), -1, 1);
        Assert.Equal(expected, DimensionCopyGeometry.SelectFace(witness, [face], DimensionCopyTolerances.Default));
    }
}
