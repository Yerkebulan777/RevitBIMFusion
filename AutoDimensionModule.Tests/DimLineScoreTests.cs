using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    private static readonly DimLineScore Base = new(0.5, 0.5, 0.5, 0.5, 0.5, 3000);

    private static double SquareIsoFtSq(double areaM2) => Math.PI / 4 * areaM2 / UnitManager.FootSqToMeterSq(1);

    private static DimLineScore Of(int wallGapMm = 500, double? minIsoFtSq = null, double? centerMm = null, double refsPerMetre = 1, double lengthMm = 3000)
        => DimLineScore.Of(1, wallGapMm, minIsoFtSq, centerMm is double mm ? DimLineScore.CenterShare(mm) : null, refsPerMetre, lengthMm);

    // Грани с шагом stepMm от startMm, count штук.
    private static IEnumerable<double> Row(double startMm, double stepMm, int count)
        => Enumerable.Range(0, count).Select(i => startMm + (i * stepMm));

    private static DimLineScore OfFaces(IEnumerable<double> alongMm, double lengthMm)
        => Of(refsPerMetre: DimensionReferenceDensity.PeakPerMetre([.. alongMm], DimensionThresholds.ReferenceDensityWindowMm), lengthMm: lengthMm);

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
    public void CenterIsOneUpTo500AndZeroAtFiveMetres()
    {
        Assert.Equal(0.5, Of().Center);
        Assert.Equal(1, Of(centerMm: 0).Center);
        Assert.Equal(1, Of(centerMm: 500).Center);
        Assert.Equal(0.5, Of(centerMm: 2750).Center, 9);
        Assert.Equal(0, Of(centerMm: 5000).Center);
        Assert.Equal(0, Of(centerMm: 7000).Center);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.5, 1)]
    [InlineData(2d / 3, 1)]
    [InlineData(1, 17d / 18)]
    [InlineData(5, 5d / 18)]
    [InlineData(20d / 3, 0)]
    [InlineData(20, 0)]
    public void DensityIsOneUpToBestSpacingAndZeroTenTimesDenser(double refsPerMetre, double expected) =>
        Assert.Equal(expected, Of(refsPerMetre: refsPerMetre).Density, 9);

    [Fact]
    public void CriticalFromCriticalSpacing()
    {
        Assert.True(Of(refsPerMetre: 20d / 3).Critical);
        Assert.True(Of(refsPerMetre: 7).Critical);
        Assert.False(Of(refsPerMetre: 6.5).Critical);
        Assert.False(Of(refsPerMetre: 0, lengthMm: 0).Critical);
    }

    // Десять рядов с шагом 100 мм в начале 12-метровой линии: в среднем 12 граней на 12 м, но участок плотный.
    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(0, 100, 10).Append(6000).Append(12000), 12000);
        Assert.True(score.Critical);
        Assert.Equal(0, score.Density, 9);
    }

    // Те же 12 граней поровну по 12 м: шаг ~1090 мм, редкая линия.
    [Fact]
    public void SameCountSpreadEvenlyIsNotDense()
    {
        DimLineScore score = OfFaces(Row(0, 12000d / 11, 12), 12000);
        Assert.False(score.Critical);
        Assert.True(score.Density > 0.95);
    }

    // Короткая линия — все отрезки на окно 1000 мм: шесть отрезков на 500 мм не плотные, семь — плотные.
    [Fact]
    public void ShortLineCountsAgainstWholeWindow()
    {
        Assert.False(OfFaces(Row(0, 500d / 6, 7), 500).Critical);
        Assert.True(OfFaces(Row(0, 500d / 7, 8), 500).Critical);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 0)]
    [InlineData(2750, 0.5)]
    [InlineData(5000, 1)]
    [InlineData(9000, 1)]
    public void LengthIsZeroUpTo500AndOneFrom5000(double lengthMm, double expected) =>
        Assert.Equal(expected, Of(lengthMm: lengthMm).Length, 9);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(15, 1)]
    [InlineData(757.5, 0.5)]
    [InlineData(1500, 0)]
    [InlineData(2000, 0)]
    [InlineData(-15, 1)]
    public void ProximityIsOneUpTo15AndZeroAt1500(double gapMm, double expected) =>
        Assert.Equal(expected, DimLineScore.ProximityShare(gapMm), 9);

    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(true, false, false, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(true, true, false, 0.5)]
    [InlineData(true, true, true, 1)]
    public void RoomsShareByPairRooms(bool leftHasRoom, bool rightHasRoom, bool sharesRoom, double expected) =>
        Assert.Equal(expected, DimLineScore.RoomsShare(leftHasRoom, rightHasRoom, sharesRoom));

    [Fact]
    public void WithPairWritesProximityAndRoomsIntoTotal()
    {
        DimLineScore paired = Base.WithPair(0, rooms: 1);
        Assert.Equal(1, paired.Proximity);
        Assert.Equal(1, paired.Rooms);
        Assert.Equal(Base.Total + 2, paired.Total, 9);
    }

    [Fact]
    public void TotalSumsAllSharesWithoutPair() =>
        Assert.Equal(0.5 * 4 + 1 + ((3000d - 500) / 4500), Base.Total, 9);

    [Fact]
    public void HigherTotalWins()
    {
        Assert.Equal(1, DimLineScore.Compare(Base with { Gap = 0.6 }, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, Base with { Gap = 0.6 }));
    }

    // |разность| < 0,05 — обе. Длина уже в сумме: 5000 против 3000 выбирает, 3100 против 3000 — ничья.
    [Fact]
    public void TieShareKeepsBoth()
    {
        DimLineScore bare = Base with { RefsPerMetre = 0 };
        Assert.Equal(0, DimLineScore.Compare(bare, bare));
        Assert.Equal(1, DimLineScore.Compare(bare with { Gap = 0.56 }, bare));
        Assert.Equal(0, DimLineScore.Compare(bare with { Gap = 0.54 }, bare));
        Assert.Equal(1, DimLineScore.Compare(bare with { LengthMm = 5000 }, bare));
        Assert.Equal(-1, DimLineScore.Compare(bare with { LengthMm = 300 }, bare));
        Assert.Equal(0, DimLineScore.Compare(bare with { LengthMm = 3100 }, bare));
    }

    [Fact]
    public void TraceShowsVerdictSharesAndLength() =>
        Assert.Equal(
            "#3>#8 winner 4.1 (w0.5 g0.6 a0.5 c0.5 d1 l1 p0 r0 ref/m 0.5) / 3.56 (w0.5 g0.5 a0.5 c0.5 d1 l0.56 p0 r0 ref/m 0.5) len 6000/3000",
            DimLineScore.Trace(3, 8, "winner", Base with { Gap = 0.6, LengthMm = 6000 }, Base));

    [Fact]
    public void TraceMarksTie() =>
        Assert.Equal(
            "#3=#8 winner tie Δ0 3.56 (w0.5 g0.5 a0.5 c0.5 d1 l0.56 p0 r0 ref/m 0.5) / 3.56 (w0.5 g0.5 a0.5 c0.5 d1 l0.56 p0 r0 ref/m 0.5) len 3000/3000",
            DimLineScore.Trace(3, 8, "winner", Base, Base));
}
