using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionReferenceDensityTests
{
    private const double Window = 1000;

    [Fact]
    public void SpacingGivesSegmentsPerMetre() =>
        Assert.Equal(1000d / 150, DimensionReferenceDensity.OfSpacing(150), 9);

    [Fact]
    public void EvenRowGivesOneOverSpacing() =>
        Assert.Equal(0.5, DimensionReferenceDensity.PeakPerMetre([0, 2000, 4000, 6000], Window), 9);

    // Ровный шаг меньше окна: окно на любом месте покрывает одно число отрезков — без ошибки «столбов и пролётов».
    [Fact]
    public void EvenFineRowIsExactlyOneOverSpacing() =>
        Assert.Equal(1000d / 160, DimensionReferenceDensity.PeakPerMetre([.. Enumerable.Range(0, 30).Select(static i => i * 160d)], Window), 9);

    // Пять отрезков по 100 мм в середине 10 м: среднее ~0,8 на метр, пик — пять отрезков и доля соседнего на окно.
    [Fact]
    public void PeakFindsDenseClusterInsideLongLine()
    {
        double[] along = [0, 5000, 5100, 5200, 5300, 5400, 5500, 10000];
        double expected = 5 + (500d / 4500);
        Assert.Equal(expected, DimensionReferenceDensity.PeakPerMetre(along, Window), 9);
    }

    [Fact]
    public void OrderOfFacesDoesNotMatter() =>
        Assert.Equal(
            DimensionReferenceDensity.PeakPerMetre([0, 5000, 5100, 5200, 10000], Window),
            DimensionReferenceDensity.PeakPerMetre([5200, 10000, 0, 5100, 5000], Window),
            9);

    // Грани укладываются в окно — все отрезки на длину окна, не на длину линии.
    [Fact]
    public void ShortSpanCountsAgainstWindow() =>
        Assert.Equal(2, DimensionReferenceDensity.PeakPerMetre([0, 100, 400], Window), 9);

    [Fact]
    public void CoincidentFacesCountAsSegment() =>
        Assert.Equal(4d / 3, DimensionReferenceDensity.PeakPerMetre([3000, 3000, 6000, 9000, 12000], Window), 9);

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 1500d })]
    public void FewerThanTwoFacesGiveZero(double[] along) =>
        Assert.Equal(0, DimensionReferenceDensity.PeakPerMetre(along, Window));

    [Fact]
    public void NonPositiveWindowGivesZero() =>
        Assert.Equal(0, DimensionReferenceDensity.PeakPerMetre([0, 100], 0));
}
