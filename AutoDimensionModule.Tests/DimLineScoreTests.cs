using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    private static readonly DimLineScore Base = new(0.5, 0.5, 0.5, 0.5, 3, 3000);

    private static double SquareIsoFtSq(double areaM2) => Math.PI / 4 * areaM2 / UnitManager.FootSqToMeterSq(1);

    private static DimLineScore Of(int wallGapMm = 500, double? minIsoFtSq = null, double? centerMm = null, int references = 3, double lengthMm = 3000)
        => DimLineScore.Of(1, wallGapMm, minIsoFtSq, centerMm is double mm ? DimLineScore.CenterShare(mm) : null, references, lengthMm);

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, 0.5)]
    [InlineData((int)BoundaryWeight.Invisible, 0)]
    public void WeightShareRunsFromInsulationToInvisible(int weight, double expected) =>
        Assert.Equal(expected, DimLineScore.WeightShare((BoundaryWeight)weight));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 0)]
    [InlineData(2750, 0.5)]
    [InlineData(5000, 1)]
    [InlineData(9000, 1)]
    [InlineData(int.MaxValue, 1)]
    public void GapRampsFrom500To5000(int wallGapMm, double expected) =>
        Assert.Equal(expected, Of(wallGapMm).Gap, 9);

    [Fact]
    public void AreaRampsBetweenSquaresAndIsHalfWithoutRooms()
    {
        Assert.Equal(0.5, Of().Area);
        Assert.Equal(0, Of(minIsoFtSq: SquareIsoFtSq(2.5)).Area, 9);
        Assert.Equal(1, Of(minIsoFtSq: SquareIsoFtSq(25)).Area, 9);
    }

    [Fact]
    public void CenterRampsFromZeroToFiveMetresAndIsHalfWithoutRooms()
    {
        Assert.Equal(0.5, Of().Center);
        Assert.Equal(1, Of(centerMm: 0).Center);
        Assert.Equal(0, Of(centerMm: 7000).Center);
    }

    [Theory]
    [InlineData(3, 3000, 1)]
    [InlineData(1, 2000, 1)]
    [InlineData(0, 3000, 1)]
    [InlineData(1, 0, 1)]
    [InlineData(6, 3000, 8d / 9)]
    [InlineData(5, 1000, 5d / 9)]
    [InlineData(30, 3000, 0)]
    [InlineData(60, 3000, 0)]
    public void DensityIsOneUpToBestSpacingAndZeroTenTimesDenser(int references, double lengthMm, double expected) =>
        Assert.Equal(expected, Of(references: references, lengthMm: lengthMm).Density, 9);

    [Fact]
    public void CriticalFromCriticalSpacing()
    {
        Assert.True(Of(references: 11, lengthMm: 3000).Critical);
        Assert.False(Of(references: 9, lengthMm: 3000).Critical);
        Assert.False(Of(references: 0, lengthMm: 0).Critical);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(750, 0.5)]
    [InlineData(1500, 0)]
    [InlineData(2000, 0)]
    [InlineData(-750, 0.5)]
    public void ProximityRampsFromZeroTo1500(double gapMm, double expected) =>
        Assert.Equal(expected, DimLineScore.ProximityShare(gapMm), 9);

    [Theory]
    [InlineData(true, 0.5)]
    [InlineData(false, 0.3)]
    public void ShiftIsHalfSameAndThreeTenthsOpposite(bool sameDirection, double expected) =>
        Assert.Equal(expected, Base.WithPair(0, sameDirection).Shift);

    [Fact]
    public void WithPairWritesProximityAndShiftIntoTotal()
    {
        DimLineScore paired = Base.WithPair(0, true);
        Assert.Equal(1, paired.Proximity);
        Assert.Equal(0.5, paired.Shift);
        Assert.Equal(Base.Total + 1.5, paired.Total, 9);
    }

    [Fact]
    public void TotalSumsFiveShares() =>
        Assert.Equal(0.5 * 4 + 1, Base.Total, 9);

    [Fact]
    public void HigherTotalWins()
    {
        Assert.Equal(1, DimLineScore.Compare(Base with { Gap = 0.6 }, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, Base with { Gap = 0.6 }));
    }

    // Без граней плотность 1 у обеих: сумму меняет только Gap.
    [Fact]
    public void TotalTieFallsBackToLength()
    {
        DimLineScore bare = Base with { References = 0 };
        Assert.Equal(0, DimLineScore.Compare(bare, bare));
        Assert.Equal(1, DimLineScore.Compare(bare with { Gap = 0.52, LengthMm = 6000 }, bare));
        Assert.Equal(-1, DimLineScore.Compare(bare with { LengthMm = 300 }, bare));
        Assert.Equal(0, DimLineScore.Compare(bare with { LengthMm = 3100 }, bare));
    }

    [Fact]
    public void TraceShowsVerdictSharesAndLength() =>
        Assert.Equal(
            "#3>#8 winner 3.1 (w0.5 g0.6 a0.5 c0.5 d1 p0 n0 ref/m 0.5) / 3 (w0.5 g0.5 a0.5 c0.5 d1 p0 n0 ref/m 1) len 6000/3000",
            DimLineScore.Trace(3, 8, "winner", Base with { Gap = 0.6, LengthMm = 6000 }, Base));
}
