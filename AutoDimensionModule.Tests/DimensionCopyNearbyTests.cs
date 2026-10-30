using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

/// <summary>Правило «рядом уже есть»: параллельный размер в пределах 1000 мм с перекрытием вдоль линии.</summary>
public class DimensionCopyNearbyTests
{
    private static readonly DimensionCopyTolerances _tolerances = DimensionCopyTolerances.Default;
    private static readonly CopyLinePlan _planned = new(new XYZ(0, 0, 0), new XYZ(1, 0, 0), 10);

    private static CopyExistingSpan Existing(double offsetMm, double fromFt, double toFt) =>
        new(new CopyLinePlan(new XYZ(0, UnitManager.MmToFoot(offsetMm), 0), new XYZ(1, 0, 0), 10), fromFt, toFt);

    [Theory]
    [InlineData(0, 0, 10, true)]
    [InlineData(900, 2, 6, true)]
    [InlineData(-900, 2, 6, true)]
    [InlineData(1100, 0, 10, false)]
    [InlineData(0, 11, 14, false)]
    public void NearbyIsParallelWithinRangeAndOverlapping(double offsetMm, double from, double to, bool expected) =>
        Assert.Equal(expected, DimensionCopyGeometry.IsNearbyParallel(_planned, 0, 10, Existing(offsetMm, from, to), _tolerances));

    [Fact]
    public void PerpendicularDimensionIsNotNearby()
    {
        var crossing = new CopyExistingSpan(new CopyLinePlan(new XYZ(5, -5, 0), new XYZ(0, 1, 0), 10), 0, 10);

        Assert.False(DimensionCopyGeometry.IsNearbyParallel(_planned, 0, 10, crossing, _tolerances));
    }
}
