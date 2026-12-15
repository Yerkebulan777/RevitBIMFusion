using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

/// <summary>Правило «рядом уже есть»: параллельный размер в пределах 1000 мм с перекрытием больше половины длины.</summary>
public class DimensionCopyNearbyTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;
    private static readonly CopySpan _planned = new(new CopyLinePlan(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 10), 0, 10);

    private static CopySpan Existing(double offsetMm, double fromFt, double toFt) =>
        new(new CopyLinePlan(new XYZ(0, UnitManager.MmToFoot(offsetMm), 0), new XYZ(1, 0, 0), 10), fromFt, toFt);

    [Theory]
    [InlineData(0, 0, 10, true)]
    [InlineData(900, 2, 9, true)]
    [InlineData(-900, 2, 9, true)]
    [InlineData(1100, 0, 10, false)]
    [InlineData(0, 11, 14, false)]
    [InlineData(0, 8, 14, false)]
    [InlineData(0, 0, 5, false)]
    [InlineData(0, 0, 5.1, true)]
    public void NearbyIsParallelWithinRangeAndOverlappingMoreThanHalf(double offsetMm, double from, double to, bool expected) =>
        Assert.Equal(expected, DimensionCopyGeometry.IsNearbyParallel(_planned, Existing(offsetMm, from, to), _tolerances));

    [Theory]
    [InlineData(0, 0, 10, true)]
    [InlineData(150, 0, 10, true)]
    [InlineData(-150, 0, 10, true)]
    [InlineData(151, 0, 10, false)]
    [InlineData(0, 3, 13, true)]
    [InlineData(0, 4, 10, false)]
    [InlineData(0, 0, 14, false)]
    public void SameLineIsWithinPositionToleranceAcrossAndThousandAtBothEnds(double offsetMm, double from, double to, bool expected) =>
        Assert.Equal(expected, DimensionCopyGeometry.IsSameLine(_planned, Existing(offsetMm, from, to), _tolerances));

    [Fact]
    public void OppositeLineDirectionIsStillNearby()
    {
        var reversed = new CopySpan(new CopyLinePlan(new XYZ(10, 0, 0), new XYZ(-1, 0, 0), 10), 0, 10);

        Assert.True(DimensionCopyGeometry.IsNearbyParallel(_planned, reversed, _tolerances));
    }

    [Fact]
    public void LineFromExtentSpansAllPartsAlongTheFrame()
    {
        CopyLinePlan frame = new(new XYZ(1, 1, 0), new XYZ(1, 0, 0), 1);

        CopyLinePlan? line = DimensionCopyGeometry.LineFromExtent(frame, [(2, 1), (6, 1), (4, 0.5)], 1e-6);

        Assert.NotNull(line);
        Assert.Equal(6, line.Value.Length, 9);
        Assert.Equal(2, line.Value.Start.X, 9);
        Assert.Equal(1, line.Value.Start.Y, 9);
        Assert.Equal(1, line.Value.Direction.X, 9);
    }

    [Fact]
    public void LineFromExtentShorterThanMinimumIsNull() =>
        Assert.Null(DimensionCopyGeometry.LineFromExtent(new CopyLinePlan(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 1), [(3, 0)], 1e-6));

    [Fact]
    public void PerpendicularDimensionIsNotNearby()
    {
        var crossing = new CopySpan(new CopyLinePlan(new XYZ(5, -5, 0), new XYZ(0, 1, 0), 10), 0, 10);

        Assert.False(DimensionCopyGeometry.IsNearbyParallel(_planned, crossing, _tolerances));
    }
}
