using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionReferenceDensityTests
{
    // Грани по длинам отрезков от 0.
    private static double StepOf(params double[] segmentsMm)
    {
        var along = new List<double> { 0 };
        foreach (double segment in segmentsMm)
        {
            along.Add(along[^1] + segment);
        }

        return DimensionReferenceDensity.StepMm(along);
    }

    // Ряд из трёх — самый длинный / 3: 140 / 3.
    [Fact]
    public void ThreeInRowGiveLongestOverThree() => Assert.Equal(140d / 3, StepOf(2000, 140, 120, 140, 2000), 9);

    // Пять по 240 мм — 48: плотнее, чем любые три из них (80).
    [Fact]
    public void LongerRunLowersStep() => Assert.Equal(48, StepOf(9000, 240, 240, 240, 240, 240, 9000), 9);

    // Больше пяти размеров подряд не считается: восемь по 240 мм — тоже 48 (240 / 5), не 30 (240 / 8).
    [Fact]
    public void RunLongerThanFiveDoesNotCount() => Assert.Equal(48, StepOf(240, 240, 240, 240, 240, 240, 240, 240), 9);

    // Один короткий — ряд из одного: 40 мм.
    [Fact]
    public void SingleShortSegmentIsRun() => Assert.Equal(40, StepOf(2000, 40, 2000), 9);

    // Два по 90 мм — 45: плотнее одиночных 90.
    [Fact]
    public void TwoInRowGiveLongestOverTwo() => Assert.Equal(45, StepOf(2000, 90, 90, 2000), 9);

    // Редкая линия: ряд из трёх 3000 / 3 = 1000 — далеко от среднего 150.
    [Fact]
    public void SparseLineGivesLargeStep() => Assert.Equal(1000, StepOf(2000, 1500, 3000), 9);

    // Размер — целые мм: 150,4 и 149,6 — оба 150, шаг ровно 50.
    [Fact]
    public void SegmentsRoundToWholeMm() => Assert.Equal(50, StepOf(150.4, 120, 149.6), 9);

    [Fact]
    public void OrderOfFacesDoesNotMatter() =>
        Assert.Equal(
            DimensionReferenceDensity.StepMm([0, 5000, 5100, 5200, 5300, 10000]),
            DimensionReferenceDensity.StepMm([5200, 10000, 0, 5300, 5100, 5000]));

    [Fact]
    public void CoincidentFacesAreZeroSegments() => Assert.Equal(0, DimensionReferenceDensity.StepMm([0, 0, 0, 0]));

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 1500d })]
    public void FewerThanTwoFacesGiveInfinity(double[] along) =>
        Assert.True(double.IsPositiveInfinity(DimensionReferenceDensity.StepMm(along)));

    [Fact]
    public void FormatMmIsWholeMmOrInfinity()
    {
        Assert.Equal("47", DimensionReferenceDensity.FormatMm(140d / 3));
        Assert.Equal("∞", DimensionReferenceDensity.FormatMm(double.PositiveInfinity));
    }
}
