using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    private static readonly DimLineScore Base = new(0.5, 0.5, 0.5, 0.5, double.PositiveInfinity, 3000);

    private static double SquareIsoFtSq(double areaM2) => Math.PI / 4 * areaM2 / UnitManager.FootSqToMeterSq(1);

    private static DimLineScore Of(int wallGapMm = 500, double? minIsoFtSq = null, double? centerMm = null, double densityStepMm = double.PositiveInfinity, double lengthMm = 3000)
        => DimLineScore.Of(1, wallGapMm, minIsoFtSq, centerMm is double mm ? DimLineScore.CenterShare(mm) : null, densityStepMm, lengthMm);

    // Грани с шагом stepMm от startMm, count штук.
    private static IEnumerable<double> Row(double startMm, double stepMm, int count)
        => Enumerable.Range(0, count).Select(i => startMm + (i * stepMm));

    private static DimLineScore OfFaces(IEnumerable<double> alongMm, double lengthMm)
        => Of(densityStepMm: DimensionReferenceDensity.StepMm([.. alongMm]), lengthMm: lengthMm);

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
        Assert.Equal(0, Of().Center);
        Assert.Equal(1, Of(centerMm: 0).Center);
        Assert.Equal(1, Of(centerMm: 500).Center);
        Assert.Equal(0.5, Of(centerMm: 2750).Center, 9);
        Assert.Equal(0, Of(centerMm: 5000).Center);
        Assert.Equal(0, Of(centerMm: 7000).Center);
    }

    // Шаг плотности: 50 мм и меньше — 0, 150 мм (3 · 50) и больше — 1, между — линейно.
    [Theory]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(400, 1)]
    [InlineData(150, 1)]
    [InlineData(100, 0.5)]
    [InlineData(50, 0)]
    [InlineData(10, 0)]
    public void DensityIsOneFromMediumAndZeroAtCritical(double densityStepMm, double expected) =>
        Assert.Equal(expected, Of(densityStepMm: densityStepMm).Density, 9);

    // Критическая — строго меньше порога: ровно 50 уже нет.
    [Fact]
    public void CriticallyDenseBelowCriticalStep()
    {
        Assert.True(Of(densityStepMm: 49.9).IsCriticallyDense);
        Assert.False(Of(densityStepMm: 50).IsCriticallyDense);
        Assert.False(Of(densityStepMm: 50.1).IsCriticallyDense);
        Assert.False(Of().IsCriticallyDense);
    }

    // Стена ровно 150 мм: грани из футов Revit с округлением до 0,001 мм — три подряд 150, 120, 150 не критичны при любом положении на плане,
    // 149, 120, 149 — критичны.
    [Theory]
    [InlineData(0)]
    [InlineData(402.9405)]
    [InlineData(31407.4495)]
    [InlineData(-28638.4565)]
    public void BoundaryHoldsAfterFeetRoundTrip(double startMm)
    {
        Assert.False(OfFaces(RoundTrip(startMm, 0, 150, 270, 420), 420).IsCriticallyDense);
        Assert.True(OfFaces(RoundTrip(startMm, 0, 149, 269, 418), 418).IsCriticallyDense);
    }

    private static double[] RoundTrip(double startMm, params double[] alongMm)
        => [.. alongMm.Select(mm => UnitManager.FootToMm(UnitManager.MmToFoot(startMm + mm)))];

    // Счёт по граням, порог по умолчанию 50: шаг и тесные — из одного расчёта.
    private static DimLineScore Joinable(params double[] alongMm)
    {
        DimensionReferenceDensity.Profile density = DimensionReferenceDensity.Measure(alongMm);
        return Of(densityStepMm: density.StepMm) with { CrowdedCount = density.CrowdedCount };
    }

    // Рисунок: две плотные линии с общей стеной в торце. Верхняя 900, 120, 100, 80 и нижняя 80, 100, 120, 900 —
    // по три тесных. Грани стены общие: 900, 120, 100, 80, 100, 120, 900 — пять тесных на одной линии вместо шести на двух.
    // Шаг склейки (24) хуже, чем у каждой (40), но тесных подписей меньше — склейка берётся.
    [Fact]
    public void SharedWallEndJoinOfDenseLinesIsTaken()
    {
        DimLineScore top = Joinable(0, 900, 1020, 1120, 1200);
        DimLineScore bottom = Joinable(1120, 1200, 1300, 1420, 2320);
        DimLineScore joined = Joinable(0, 900, 1020, 1120, 1200, 1300, 1420, 2320);
        Assert.True(top.IsCriticallyDense);
        Assert.True(bottom.IsCriticallyDense);
        Assert.Equal((3, 3, 5), (top.CrowdedCount, bottom.CrowdedCount, joined.CrowdedCount));
        Assert.False(DimLineScore.WorsensDensity(joined, top, bottom));
    }

    // Плотная + 120 мм за стеной: ряд удлиняется до 120, 100, 80, 120 — четыре тесных против трёх, «нет».
    [Fact]
    public void JoinAddingCrowdedDimensionIsRefused()
    {
        DimLineScore top = Joinable(0, 900, 1020, 1120, 1200);
        DimLineScore tail = Joinable(1200, 1320, 2220);
        DimLineScore joined = Joinable(0, 900, 1020, 1120, 1200, 1320, 2220);
        Assert.Equal((3, 0, 4), (top.CrowdedCount, tail.CrowdedCount, joined.CrowdedCount));
        Assert.True(DimLineScore.WorsensDensity(joined, top, tail));
    }

    // Две не плотные: 900, 140, 140 и 140, 900 сливаются в три по 140 — склейка стала бы плотной, «нет».
    [Fact]
    public void JoinOfSparseLinesMustStaySparse()
    {
        DimLineScore top = Joinable(0, 900, 1040, 1180);
        DimLineScore bottom = Joinable(1180, 1320, 2220);
        DimLineScore joined = Joinable(0, 900, 1040, 1180, 1320, 2220);
        Assert.False(top.IsCriticallyDense);
        Assert.False(bottom.IsCriticallyDense);
        Assert.True(joined.IsCriticallyDense);
        Assert.True(DimLineScore.WorsensDensity(joined, top, bottom));
    }

    // Счёта у линии нет — тесных у неё 0.
    [Fact]
    public void MissingScoreCountsNoCrowded()
    {
        Assert.False(DimLineScore.WorsensDensity(Base, null, null));
        Assert.True(DimLineScore.WorsensDensity(Base with { CrowdedCount = 1 }, null, null));
    }

    // Три размера по 100 мм в середине 12-метровой линии: длина линии плотность не разбавляет.
    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(6000, 100, 4).Prepend(0).Append(12000), 12000);
        Assert.True(score.IsCriticallyDense);
        Assert.Equal(0, score.Density, 9);
    }

    // Три размера по 300 мм (шаг 100, d = 0,5) — одни и между длинными по 5 м: длинные размеры шаг не меняют.
    [Fact]
    public void LongTailsDoNotChangeDensity()
    {
        DimLineScore alone = OfFaces(Row(0, 300, 4), 900);
        DimLineScore tails = OfFaces(Row(0, 300, 4).Prepend(-5000).Append(5900), 10900);
        Assert.Equal(0.5, alone.Density, 9);
        Assert.Equal(alone.Density, tails.Density, 9);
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
        DimLineScore paired = Base.WithPair(0, rooms: 1, between: 0.5);
        Assert.Equal(1, paired.Proximity);
        Assert.Equal(1, paired.Rooms);
        Assert.Equal(0.5, paired.Between);
        Assert.Equal(Base.Total + 2.5, paired.Total, 9);
    }

    // Стена между линиями: полностью перекрывает любую — 0; частично (от половины) — 0,5; меньше половины или стен нет — 1.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0.49, 1)]
    [InlineData(0.5, 0.5)]
    [InlineData(0.99, 0.5)]
    [InlineData(1, 0)]
    public void BetweenShareByWallCoverage(double coverage, double expected) =>
        Assert.Equal(expected, DimLineScore.BetweenShare(coverage));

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
        Assert.Equal(0, DimLineScore.Compare(Base, Base));
        Assert.Equal(1, DimLineScore.Compare(Base with { Gap = 0.56 }, Base));
        Assert.Equal(0, DimLineScore.Compare(Base with { Gap = 0.54 }, Base));
        Assert.Equal(1, DimLineScore.Compare(Base with { LengthMm = 5000 }, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base with { LengthMm = 300 }, Base));
        Assert.Equal(0, DimLineScore.Compare(Base with { LengthMm = 3100 }, Base));
    }

    [Fact]
    public void TraceShowsVerdictSharesAndLength() =>
        Assert.Equal(
            "#3>#8 winner 4.1 (w0.5 g0.6 a0.5 c0.5 d1 l1 p0 r0 b0 densityStep ∞) / 3.56 (w0.5 g0.5 a0.5 c0.5 d1 l0.56 p0 r0 b0 densityStep ∞) len 6000/3000",
            DimLineScore.Trace(3, 8, "winner", Base with { Gap = 0.6, LengthMm = 6000 }, Base));

    [Fact]
    public void TraceMarksTie() =>
        Assert.Equal(
            "#3=#8 winner tie Δ0 3.56 (w0.5 g0.5 a0.5 c0.5 d1 l0.56 p0 r0 b0 densityStep ∞) / 3.56 (w0.5 g0.5 a0.5 c0.5 d1 l0.56 p0 r0 b0 densityStep ∞) len 3000/3000",
            DimLineScore.Trace(3, 8, "winner", Base, Base));
}
