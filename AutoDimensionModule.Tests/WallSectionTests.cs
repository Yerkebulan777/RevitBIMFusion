using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class WallSectionTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, -1)]
    [InlineData(-1, 1)]
    [InlineData(-1, -1)]
    public void DiagonalOpeningRemovesProjectionOfAllBoxCorners(double xSign, double ySign)
    {
        double s = Math.Sqrt(0.5);
        var axis = new LabelPoint(xSign * s, ySign * s);
        var opening = new XyBox(0, 0, 2, 1);
        List<(double A, double B)> wall = [(-10, 10)];

        List<(double A, double B)> kept = LabelWallSection.SubtractOpening(wall, opening, axis, 0.005);

        double[] corners = [0, 2 * axis.X, axis.Y, (2 * axis.X) + axis.Y];
        Assert.Equal(2, kept.Count);
        Assert.Equal(-10, kept[0].A);
        Assert.Equal(corners.Min() - 0.005, kept[0].B, 9);
        Assert.Equal(corners.Max() + 0.005, kept[1].A, 9);
        Assert.Equal(10, kept[1].B);
    }

    [Fact]
    public void OpeningCoveringWholeWallLeavesSuccessfulEmptySection()
    {
        List<(double A, double B)> wall = [(0, 10)];
        var opening = new XyBox(-1, -1, 11, 1);

        List<(double A, double B)> kept = LabelWallSection.SubtractOpening(wall, opening, new LabelPoint(1, 0), 0.005);

        Assert.Empty(kept);
    }

    [Fact]
    public void OpeningOutsideWallPreservesSection()
    {
        List<(double A, double B)> wall = [(0, 10)];
        var opening = new XyBox(11, -1, 12, 1);

        List<(double A, double B)> kept = LabelWallSection.SubtractOpening(wall, opening, new LabelPoint(1, 0), 0.005);

        Assert.Equal(wall, kept);
    }

    [Fact]
    public void OverlappingOpeningsPreserveOnlyRemainingWallSpans()
    {
        List<(double A, double B)> wall = [(0, 10)];
        var axis = new LabelPoint(1, 0);
        List<(double A, double B)> first = LabelWallSection.SubtractOpening(wall, new XyBox(2, -1, 6, 1), axis, 0.005);

        List<(double A, double B)> kept = LabelWallSection.SubtractOpening(first, new XyBox(4, -1, 8, 1), axis, 0.005);

        Assert.Equal(2, kept.Count);
        Assert.Equal((0d, 1.995), kept[0]);
        Assert.Equal((8.005, 10d), kept[1]);
    }
}
