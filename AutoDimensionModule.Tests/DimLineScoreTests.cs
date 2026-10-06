using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    private static readonly DimLineScore Base = new(0.5, 0.5, 0.5, 0.5, double.PositiveInfinity, 3000);

    private static double SquareIsoFtSq(double areaM2) => Math.PI / 4 * areaM2 / UnitManager.FootSqToMeterSq(1);

    // Граней нет: шаг ∞, тесных нет.
    private static DimLineScore Of(int wallGapMm = 500, double? isoFtSq = null, double? centerMm = null, double lengthMm = 3000)
        => DimLineScore.Of(1, wallGapMm, isoFtSq, centerMm is double mm ? DimLineScore.CenterShare(mm) : 0, DimensionReferenceDensity.Measure([]), lengthMm);

    // Грани с шагом stepMm от startMm, count штук.
    private static IEnumerable<double> Row(double startMm, double stepMm, int count)
        => Enumerable.Range(0, count).Select(i => startMm + (i * stepMm));

    // Шаг и тесные — из одних граней, как у DimLine.WithScore.
    private static DimLineScore OfFaces(IEnumerable<double> alongMm, double lengthMm)
        => DimLineScore.Of(1, 500, null, 0, DimensionReferenceDensity.Measure([.. alongMm]), lengthMm);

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
        Assert.Equal(0, Of(isoFtSq: SquareIsoFtSq(2.5)).Area, 9);
        Assert.Equal(1, Of(isoFtSq: SquareIsoFtSq(25)).Area, 9);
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

    // Шаг плотности: только 0 или 1. Меньше 50 мм (критический, тесные есть) — 0, 50 мм и больше — 1, без промежуточных значений.
    // Грани: три размера по 3 · шаг — шаг ровно такой; ∞ — граней нет. Меньше 50 — плотная, тесных три.
    [Theory]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(400, 1)]
    [InlineData(150, 1)]
    [InlineData(100, 1)]
    [InlineData(50, 1)]
    [InlineData(49, 0)]
    [InlineData(10, 0)]
    public void DensityIsZeroOnlyWhenCritical(double densityStepMm, double expected)
    {
        DimLineScore score = double.IsPositiveInfinity(densityStepMm) ? Of() : OfFaces(Row(0, 3 * densityStepMm, 4), 9 * densityStepMm);
        Assert.Equal(densityStepMm, score.DensityStepMm);
        Assert.Equal(expected, score.Density, 9);
        Assert.Equal(densityStepMm < 50 ? 3 : 0, score.CrowdedCount);
    }

    // Три размера по 100 мм в середине 12-метровой линии: длина линии плотность не разбавляет.
    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(6000, 100, 4).Prepend(0).Append(12000), 12000);
        Assert.Equal(3, score.CrowdedCount);
        Assert.Equal(0, score.Density, 9);
    }

    // Три размера по 300 мм (шаг 100, d = 1) — одни и между длинными по 5 м: длинные размеры шаг не меняют.
    [Fact]
    public void LongTailsDoNotChangeDensity()
    {
        DimLineScore alone = OfFaces(Row(0, 300, 4), 900);
        DimLineScore tails = OfFaces(Row(0, 300, 4).Prepend(-5000).Append(5900), 10900);
        Assert.Equal(1, alone.Density, 9);
        Assert.Equal(alone.Density, tails.Density, 9);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(50, 0)]
    [InlineData(2525, 0.5)]
    [InlineData(5000, 1)]
    [InlineData(9000, 1)]
    public void LengthIsZeroUpTo50AndOneFrom5000(double lengthMm, double expected) =>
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
        DimLineScore paired = Base.WithPair(0, rooms: 1, between: 0.5, shift: 1);
        Assert.Equal(1, paired.Proximity);
        Assert.Equal(1, paired.Rooms);
        Assert.Equal(0.5, paired.Between);
        Assert.Equal(1, paired.Shift);
        Assert.Equal(Base.Total + 3.5, paired.Total, 9);
    }

    // Правило пары 10: общий счёт склейки меньше порога (MergeMinScore) — пары нет, ровно порог берётся. Нулевой порог (09) не отказывает.
    [Theory]
    [InlineData(2.99, 3, "score 2.99<3 w2.99 g0 a0 c0 d0 l0 p0 r0 b0 s0 o0")]
    [InlineData(0, 3, "score 0<3 w0 g0 a0 c0 d0 l0 p0 r0 b0 s0 o0")]
    [InlineData(3, 3, null)]
    [InlineData(7.5, 3, null)]
    [InlineData(0, 0, null)]
    public void MergeScoreBelowMinimumIsRefused(double total, double minScore, string? why)
    {
        DimLineScore score = new(total, 0, 0, 0, 0, 50, CrowdedCount: 1);
        Assert.Equal(why, RoomLineMerger.ScoreMiss(score, minScore));
    }

    // Среднее до своих параллельных стен: ≤ 300 мм — 1, ≥ 3000 мм — 0. Своих нет — 0,5.
    [Theory]
    [InlineData(null, 0.5)]
    [InlineData(0, 1)]
    [InlineData(300, 1)]
    [InlineData(1650, 0.5)]
    [InlineData(3000, 0)]
    [InlineData(5000, 0)]
    public void OwnWallIsOneUpTo300AndZeroAt3000(int? meanMm, double expected) =>
        Assert.Equal(expected, DimLineScore.OwnWallShare(meanMm), 9);

    // Нормали сдвига пары: в одну сторону — 1, встречные — 0.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ShiftShareIsOneForSameDirectionAndZeroForOpposed(bool opposes, double expected) =>
        Assert.Equal(expected, DimLineScore.ShiftShare(opposes));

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
        Assert.Equal(0.5 * 4 + 1 + ((3000d - 50) / 4950), Base.Total, 9);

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
            "#3>#8 winner 4.1 (w0.5 g0.6 a0.5 c0.5 d1 l1 p0 r0 b0 s0 o0 densityStep ∞) / 3.6 (w0.5 g0.5 a0.5 c0.5 d1 l0.6 p0 r0 b0 s0 o0 densityStep ∞) len 6000/3000",
            DimLineScore.Trace(3, 8, "winner", Base with { Gap = 0.6, LengthMm = 6000 }, Base));

    [Fact]
    public void TraceMarksTie() =>
        Assert.Equal(
            "#3=#8 winner tie Δ0 3.6 (w0.5 g0.5 a0.5 c0.5 d1 l0.6 p0 r0 b0 s0 o0 densityStep ∞) / 3.6 (w0.5 g0.5 a0.5 c0.5 d1 l0.6 p0 r0 b0 s0 o0 densityStep ∞) len 3000/3000",
            DimLineScore.Trace(3, 8, "winner", Base, Base));
}
