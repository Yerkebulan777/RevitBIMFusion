using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    // Коллизий нет — k = 1: Total = 3.5.
    private static readonly DimLineScore Base = new(0.5, 0.5, 0.5, double.PositiveInfinity);

    private static double SquareIsoFtSq(double areaM2) => Math.PI / 4 * areaM2 / UnitManager.FootSqToMeterSq(1);

    // Граней нет: шаг ∞, тесных нет.
    private static DimLineScore Of(int wallGapMm = 500, double? isoFtSq = null, double? centerMm = null, int collisions = 0)
        => DimLineScore.Of(wallGapMm, isoFtSq, centerMm is double mm ? DimLineScore.CenterShare(mm) : 0.5, DimensionReferenceDensity.Measure([])) with { CollisionCount = collisions };

    // Грани с шагом stepMm от startMm, count штук.
    private static IEnumerable<double> Row(double startMm, double stepMm, int count)
        => Enumerable.Range(0, count).Select(i => startMm + (i * stepMm));

    // Шаг и тесные — из одних граней, как у DimLine.WithScore.
    private static DimLineScore OfFaces(IEnumerable<double> alongMm)
        => DimLineScore.Of(500, null, 0.5, DimensionReferenceDensity.Measure([.. alongMm]));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(500, 0)]
    [InlineData(1750, 0.5)]
    [InlineData(2999, 0.9996)]
    [InlineData(3000, 1)]
    [InlineData(5000, 1)]
    [InlineData(9000, 1)]
    [InlineData(int.MaxValue, 1)]
    public void GapRampsFrom500To3000AndIsOneWithoutWall(int wallGapMm, double expected) =>
        Assert.Equal(expected, Of(wallGapMm).Gap, 9);

    [Fact]
    public void AreaRampsBetweenSquaresAndIsHalfWithoutRooms()
    {
        Assert.Equal(0.5, Of().Area);
        Assert.Equal(1, Of(isoFtSq: SquareIsoFtSq(2.5)).Area, 9);
        Assert.Equal(0, Of(isoFtSq: SquareIsoFtSq(25)).Area, 9);
        Assert.Equal(1, Of(isoFtSq: SquareIsoFtSq(0)).Area, 9);
        Assert.Equal(0.5, Of(isoFtSq: SquareIsoFtSq(13.75)).Area, 9);
        Assert.Equal(0, Of(isoFtSq: SquareIsoFtSq(100)).Area, 9);
    }

    [Fact]
    public void CenterIsOneUpTo1000AndZeroAtTenMetres()
    {
        Assert.Equal(0.5, Of().Center);
        Assert.Equal(1, Of(centerMm: 0).Center);
        Assert.Equal(1, Of(centerMm: 1000).Center);
        Assert.Equal(0.5, Of(centerMm: 5500).Center, 9);
        Assert.Equal(0, Of(centerMm: 10000).Center);
        Assert.Equal(0, Of(centerMm: 12000).Center);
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
        DimLineScore score = double.IsPositiveInfinity(densityStepMm) ? Of() : OfFaces(Row(0, 3 * densityStepMm, 4));
        Assert.Equal(densityStepMm, score.DensityStepMm);
        Assert.Equal(expected, score.Density, 9);
        Assert.Equal(densityStepMm < 50 ? 3 : 0, score.CrowdedCount);
    }

    // Три размера по 100 мм в середине 12-метровой линии: длина линии плотность не разбавляет.
    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(6000, 100, 4).Prepend(0).Append(12000));
        Assert.Equal(3, score.CrowdedCount);
        Assert.Equal(0, score.Density, 9);
    }

    // Три размера по 300 мм (шаг 100, d = 1) — одни и между длинными по 5 м: длинные размеры шаг не меняют.
    [Fact]
    public void LongTailsDoNotChangeDensity()
    {
        DimLineScore alone = OfFaces(Row(0, 300, 4));
        DimLineScore tails = OfFaces(Row(0, 300, 4).Prepend(-5000).Append(5900));
        Assert.Equal(1, alone.Density, 9);
        Assert.Equal(alone.Density, tails.Density, 9);
    }

    // Длина линии: длиннее — лучше — ≤ 1000 мм — 0, ≥ 10000 мм — 1.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000, 0)]
    [InlineData(5500, 0.5)]
    [InlineData(10000, 1)]
    [InlineData(12000, 1)]
    public void LineLengthIsZeroUpTo1000AndOneFrom10000(double lengthMm, double expected) =>
        Assert.Equal(expected, DimLineScore.LengthShare(lengthMm), 9);

    // Коллизии (стены и колонны, которые режет линия): 1 — до 1 включительно, 0 — от 10, между — линейно.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(5, 5.0 / 9)]
    [InlineData(10, 0)]
    [InlineData(12, 0)]
    public void CollisionIsOneUpTo1AndZeroFrom10(int collisions, double expected) =>
        Assert.Equal(expected, Of(collisions: collisions).Collision, 9);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(15, 1)]
    [InlineData(150, 1)]
    [InlineData(825, 0.5)]
    [InlineData(1500, 0)]
    [InlineData(2000, 0)]
    [InlineData(2999, 0)]
    [InlineData(3000, -1)]
    [InlineData(-3500, -1)]
    [InlineData(-150, 1)]
    public void ProximityIsOneUpTo150AndZeroAt1500(double gapMm, double expected) =>
        Assert.Equal(expected, DimPairScore.ProximityShare(gapMm), 9);

    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(true, false, false, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(true, true, false, 0.5)]
    [InlineData(true, true, true, 1)]
    public void RoomsShareByPairRooms(bool leftHasRoom, bool rightHasRoom, bool sharesRoom, double expected) =>
        Assert.Equal(expected, DimPairScore.RoomsShare(leftHasRoom, rightHasRoom, sharesRoom));

    // Счёт пары — только Rooms, Proximity, Shift; линия в него не входит.
    [Fact]
    public void PairTotalSumsOnlyPairShares()
    {
        DimPairScore pair = DimPairScore.Of(0, rooms: 1, shift: 1);
        Assert.Equal(1, pair.Proximity);
        Assert.Equal(3, pair.Total, 9);
        Assert.Equal("3 (Rooms=1 + Overlap=0 + Shift=1 + Proximity=1 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + WallBetween=0 + Unique=0)", pair.ToString());
    }

    // Линия проходит минимум 2,5 (полный счёт, включая Length), пара — 3,5, результат — 1,5, каждая отдельно; затем общий порог склейки.
    [Theory]
    [InlineData(2.49, 0, 7, 5, "line-score 2.49<2.5 g=2.49 + o=0 + a=0 + c=0 + d=0 + k=0 + Proportion=0 + Length=0 + TextMargin=0; DensityRows=0 (вне суммы)")]
    [InlineData(2.5, 0, 3.49, 5, "pair-score 3.49<3.5 Rooms=0 + Overlap=0 + Shift=0 + Proximity=3.49 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + WallBetween=0 + Unique=0")]
    [InlineData(2.5, 1.49, 7, 5, "merge-score 1.49<1.5 g=2.5 + o=0 + a=0 + c=0 + d=0 + k=0 + Proportion=0 + Length=1.49 + TextMargin=0; DensityRows=0 (вне суммы)")]
    [InlineData(2.5, 1.5, 7, 10, null)]
    [InlineData(2.5, 1.5, 7, 11, null)]
    [InlineData(2.5, 1.5, 5, 12.01, "score 9<12.01 g=2.5 + o=0 + a=0 + c=0 + d=0 + k=0 + Proportion=0 + Length=1.5 + TextMargin=0; DensityRows=0 (вне суммы) Rooms=0 + Overlap=0 + Shift=0 + Proximity=5 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + WallBetween=0 + Unique=0")]
    public void MergeScoreBelowMinimumIsRefused(double gap, double length, double pair, double minScore, string? why)
    {
        // CollisionCount: 10 — k = 0, CrowdedCount: 1 — d = 0; сумма линии — g + l.
        DimLineScore score = new DimLineScore(gap, 0, 0, 0, CrowdedCount: 1, CollisionCount: 10) with { Length = length };
        Assert.Equal(why, RoomLineMerger.ScoreMiss(score, Pair(proximity: pair), minScore));
    }

    // Пара без коэффициентов: все 0.
    private static DimPairScore Pair(double proximity = 0) => new(proximity, 0, 0);

    // Нормали сдвига пары: в одну сторону — 1, встречные — 0.
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ShiftShareIsOneForSameDirectionAndZeroForOpposed(bool opposes, double expected) =>
        Assert.Equal(expected, DimPairScore.ShiftShare(opposes));

    // Только положение между стенами: максимум у золотого сечения с любой стороны.
    [Theory]
    [InlineData(3000, 3000, 0.5)]
    [InlineData(3000, 4242.640687119285, 0.8601050226)]
    [InlineData(4854.101966249685, 3000, 1)]
    [InlineData(3000, 4854.101966249685, 1)]
    [InlineData(3000, 6000, 0.7797899548)]
    [InlineData(6000, 3000, 0.7797899548)]
    [InlineData(3000, 9000, 0.3584940857)]
    [InlineData(0, 3000, 0)]
    [InlineData(3000, 0, 0)]
    [InlineData(-1, 3000, 0)]
    [InlineData(1, 2.618033988749895, 0.5)]
    [InlineData(2.618033988749895, 1, 0.5)]
    [InlineData(1, 4.23606797749979, 0)]
    [InlineData(4.23606797749979, 1, 0)]
    [InlineData(1, 10, 0)]
    public void ProportionScoresGoldenDivisionOfWallDistances(double forward, double backward, double expected) =>
        Assert.Equal(expected, DimLineScore.ProportionShare(forward, backward), 9);

    [Fact]
    public void MergeTotalAndFactorsIncludeProportionAndLength()
    {
        DimLineScore merge = new DimLineScore(0, 0, 0, 0) with { Proportion = 0.5, Length = 0.5 };
        Assert.Equal(3, merge.Total, 9);
        Assert.Contains("Proportion=0.5 + Length=0.5 + TextMargin=0; DensityRows=0 (вне суммы)", merge.Factors());
    }

    // Доля короткой линии над длинной: целиком — 1, половина — 0,5, не перекрываются или зазор вдоль — 0.
    [Theory]
    [InlineData(10, 10, 1)]
    [InlineData(5, 10, 0.5)]
    [InlineData(0, 10, 0)]
    [InlineData(-3, 10, 0)]
    [InlineData(5, 0, 0)]
    public void OverlapShareIsFractionOfShortLine(double overlap, double shortLength, double expected) =>
        Assert.Equal(expected, DimPairScore.OverlapShare(overlap, shortLength), 9);

    [Fact]
    public void PairTotalAndFactorsIncludeOverlap()
    {
        DimPairScore pair = DimPairScore.Of(0, rooms: 1, shift: 1) with { Overlap = 0.5 };
        Assert.Equal(3.5, pair.Total, 9);
        Assert.Contains(" + Overlap=0.5 ", pair.ToString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(304.8)]
    [InlineData(1000)]
    public void ProportionIsIndependentOfUnitsAndWallSide(double scale)
    {
        Assert.Equal(0.9212958691, DimLineScore.ProportionShare(1.5 * scale, scale), 9);
        Assert.Equal(0.9212958691, DimLineScore.ProportionShare(scale, 1.5 * scale), 9);
    }

    // Родители склейки (голова и сосед) общую грань не создают; нужна ещё одна живая линия. Ушедшая линия грань отдаёт.
    [Fact]
    public void FaceUsageIgnoresParentsAndCountsOnlyLiveOtherLines()
    {
        FaceKey a = new(1, 0, 0, 0), b = new(2, 1, 0, 0), c = new(3, 2, 0, 0), d = new(4, 3, 0, 0);
        var usage = new FaceUsage();
        FaceKey[] head = [a, b], partner = [b], third = [a, c, d];
        usage.Add(head);
        usage.Add(partner);
        usage.Add(third);
        Assert.Equal(0.5, usage.UniqueShare([a, b], head, partner));
        Assert.Equal(0, usage.UniqueShare([a], head, partner));
        Assert.Equal(0.5, usage.UniqueShare([c, new(9, 0, 0, 0)], head, partner));
        Assert.Equal(1, usage.UniqueShare([new(9, 0, 0, 0)], head, partner));
        Assert.Equal(0, usage.UniqueShare([], head, partner));
        Assert.Equal(0.75, usage.UniqueShare([a, b, new(9, 0, 0, 0), new(10, 0, 0, 0)], head, partner));
        Assert.Equal(0.25, usage.UniqueShare([a, c, d, new(9, 0, 0, 0)], head, partner));
        usage.Remove(third);
        Assert.Equal(1, usage.UniqueShare([a, b], head, partner));
    }

    // Счёт коллизий доходит из WithScore в DimLine.Score: без граней, только k.
    // a и c усредняются по Rooms и EnteredRooms; MeanIsoperimetricAreaFtSq (порядок склейки) остаётся по владельцам.
    [Fact]
    public void WithScoreAveragesOwnedAndEnteredRooms()
    {
        RoomRef small = new(new ElementId(1), 10, XYZ.Zero);
        RoomRef big = new(new ElementId(2), 1000, new XYZ(0, 20, 0));
        DimLine owned = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [small]);
        DimLine entered = owned with { EnteredRooms = [big] };
        DimLine both = owned with { Rooms = [small, big] };

        DimLineScore scoreEntered = entered.WithScore([], 0).Score!.Value;
        DimLineScore scoreBoth = both.WithScore([], 0).Score!.Value;

        Assert.Equal(scoreBoth.Area, scoreEntered.Area, 9);
        Assert.Equal(scoreBoth.Center, scoreEntered.Center, 9);
        Assert.Equal(10, entered.MeanIsoperimetricAreaFtSq());
    }

    [Fact]
    public void WithScoreWithoutRoomsUsesHalfCenterShare()
    {
        var line = new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 1, 0, []);
        Assert.Equal(0.5, line.WithScore([], collisionCount: 0).Score!.Value.Center);
    }

    [Fact]
    public void WithScoreCarriesCollisionCountIntoTheScore()
    {
        var line = new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 1, 0, []);
        DimLineScore score = line.WithScore([], collisionCount: 10).Score!.Value;
        Assert.Equal(10, score.CollisionCount);
        Assert.Equal(0, score.Collision, 9);
    }

    [Fact]
    public void LineTotalSumsOnlyLineShares() =>
        Assert.Equal(0.5 * 3 + 1 + 1, Base.Total, 9);

    [Fact]
    public void HigherTotalWins()
    {
        Assert.Equal(1, DimLineScore.Compare(Base with { Gap = 0.6 }, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, Base with { Gap = 0.6 }));
    }

    // |разность| < 0,05 — обе.
    [Fact]
    public void TieShareKeepsBoth()
    {
        Assert.Equal(0, DimLineScore.Compare(Base, Base));
        Assert.Equal(1, DimLineScore.Compare(Base with { Gap = 0.56 }, Base));
        Assert.Equal(0, DimLineScore.Compare(Base with { Gap = 0.54 }, Base));
    }

    [Fact]
    public void TraceShowsVerdictSharesAndLength() =>
        Assert.Equal(
            "#3>#8 winner 3.6 (g=0.6 + o=0 + a=0.5 + c=0.5 + d=1 + k=1 + Proportion=0 + Length=0 + TextMargin=0; DensityRows=0 (вне суммы); densityStep ∞) / 3.5 (g=0.5 + o=0 + a=0.5 + c=0.5 + d=1 + k=1 + Proportion=0 + Length=0 + TextMargin=0; DensityRows=0 (вне суммы); densityStep ∞) len 6000/3000",
            DimLineScore.Trace(3, 8, "winner", Base with { Gap = 0.6 }, Base, 6000, 3000));

    [Fact]
    public void TraceMarksTie() =>
        Assert.Equal(
            "#3=#8 winner tie Δ0 3.5 (g=0.5 + o=0 + a=0.5 + c=0.5 + d=1 + k=1 + Proportion=0 + Length=0 + TextMargin=0; DensityRows=0 (вне суммы); densityStep ∞) / 3.5 (g=0.5 + o=0 + a=0.5 + c=0.5 + d=1 + k=1 + Proportion=0 + Length=0 + TextMargin=0; DensityRows=0 (вне суммы); densityStep ∞) len 3000/3000",
            DimLineScore.Trace(3, 8, "winner", Base, Base, 3000, 3000));
}
