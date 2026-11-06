using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimLineScoreTests
{
    private static readonly DimLineScore Base = new(0.5, 0.5, double.PositiveInfinity);

    private static double SquareIsoFtSq(double areaM2) => Math.PI / 4 * areaM2 / UnitManager.FootSqToMeterSq(1);

    private static DimLineScore Of(int wallGapMm = 500, double? isoFtSq = null, int collisions = 0)
        => DimLineScore.Calculate(wallGapMm, isoFtSq, DimensionReferenceDensity.MeasureSpacing([])) with { CollisionCount = collisions };

    private static IEnumerable<double> Row(double startMm, double stepMm, int count)
        => Enumerable.Range(0, count).Select(i => startMm + (i * stepMm));

    private static DimLineScore OfFaces(IEnumerable<double> alongMm)
        => DimLineScore.Calculate(500, null, DimensionReferenceDensity.MeasureSpacing([.. alongMm]));

    [Theory]
    [InlineData(0, -1)]
    [InlineData(300, -1)]
    [InlineData(975, -0.5)]
    [InlineData(1650, 0)]
    [InlineData(2325, 0.5)]
    [InlineData(3000, 1)]
    [InlineData(5000, 1)]
    [InlineData(9000, 1)]
    [InlineData(int.MaxValue, 1)]
    public void GapRampsFrom300To3000AndIsOneWithoutWall(int wallGapMm, double expected) =>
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
    public void PairCenterIsOneUpTo1000AndMinusOneAtTenMetres()
    {
        Assert.Equal(1, DimPairScore.CenterShare(0));
        Assert.Equal(1, DimPairScore.CenterShare(1000));
        Assert.Equal(0, DimPairScore.CenterShare(5500), 9);
        Assert.Equal(-1, DimPairScore.CenterShare(10000));
        Assert.Equal(-1, DimPairScore.CenterShare(12000));
    }

    [Fact]
    public void MeanDensityRampsFromHalfFaceToFiveFacesPerMeter()
    {
        Assert.Equal(1, DimLineScore.MeanDensityShare(1, 2000));
        Assert.Equal(1, DimLineScore.MeanDensityShare(0, 5000));
        Assert.Equal(1, DimLineScore.MeanDensityShare(1, 5000));
        Assert.Equal(-1, DimLineScore.MeanDensityShare(5, 1000));
        Assert.Equal(-1, DimLineScore.MeanDensityShare(10, 1000));
        Assert.Equal(0, DimLineScore.MeanDensityShare(11, 4000), 9);
    }

    [Theory]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(400, 1)]
    [InlineData(150, 1)]
    [InlineData(100, 1)]
    [InlineData(99, 0)]
    [InlineData(50, 0)]
    [InlineData(49, -1)]
    [InlineData(10, -1)]
    public void DensityIsMinusOneWhenCriticalZeroBelowDoubleStep(double densityStepMm, double expected)
    {
        DimLineScore score = double.IsPositiveInfinity(densityStepMm) ? Of() : OfFaces(Row(0, 3 * densityStepMm, 4));
        Assert.Equal(densityStepMm, score.DensityStepMm);
        Assert.Equal(expected, score.Density, 9);
        Assert.Equal(densityStepMm < 50 ? 3 : 0, score.CrowdedCount);
    }

    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(6000, 100, 4).Prepend(0).Append(12000));
        Assert.Equal(3, score.CrowdedCount);
        Assert.Equal(-1, score.Density, 9);
    }

    [Fact]
    public void LongTailsDoNotChangeDensity()
    {
        DimLineScore alone = OfFaces(Row(0, 300, 4));
        DimLineScore tails = OfFaces(Row(0, 300, 4).Prepend(-5000).Append(5900));
        Assert.Equal(1, alone.Density, 9);
        Assert.Equal(alone.Density, tails.Density, 9);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1000, 0)]
    [InlineData(5500, 0.5)]
    [InlineData(10000, 1)]
    [InlineData(12000, 1)]
    public void LineLengthIsZeroUpTo1000AndOneFrom10000(double lengthMm, double expected) =>
        Assert.Equal(expected, DimLineScore.LengthShare(lengthMm), 9);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(3, 0.5)]
    [InlineData(5, 0)]
    [InlineData(9, -1)]
    [InlineData(12, -1)]
    public void CollisionIsOneUpTo1ZeroAt5AndMinusOneFrom9(int collisions, double expected) =>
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

    [Fact]
    public void PairTotalSumsOnlyPairShares()
    {
        DimPairScore pair = DimPairScore.Calculate(0, rooms: 1, shift: 1);
        Assert.Equal(1, pair.Proximity);
        Assert.Equal(3, pair.Total, 9);
        Assert.Equal("3 (Rooms=1 + Overlap=0 + Shift=1 + Proximity=1 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + Unique=0 + WallBetween=0 + Duplicates=0 + Center=0)", pair.ToString());
    }

    [Theory]
    [InlineData(2.49, 0, 7, "line-score 2.49<2.5 gap=2.49 + own=0 + area=0 + stepDens=0 + meanDens=0 + clash=0 + prop=0 + len=0 + margin=0; rows=0 (not in total) short 0.01")]
    [InlineData(2.5, 0, 3.49, "pair-score 3.49<3.5 Rooms=0 + Overlap=0 + Shift=0 + Proximity=3.49 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + Unique=0 + WallBetween=0 + Duplicates=0 + Center=0 short 0.01")]
    [InlineData(2.5, 1.5, 7, null)]
    [InlineData(2.5, 1.5, 5, null)]
    public void ScoreBelowMinimumIsRefused(double gap, double length, double pair, string? why)
    {
        using var minimums = PairMinScoreScope.Legacy();
        DimLineScore score = new DimLineScore(gap, 0, 0, CollisionCount: 5) with { Length = length };
        DimPairScore pairScore = Pair(proximity: pair);
        // line-score дописывает факторы пары; pair-score печатает их сам.
        string? expected = why is null || why.StartsWith("pair-score", StringComparison.Ordinal) ? why : why + " (clash not counted) pair " + pairScore.FormatFactors();
        Assert.Equal(expected, RoomLineMerger.GetScoreRejectionReason(score, pairScore));
    }

    private static DimPairScore Pair(double proximity = 0) => new(proximity, 0, 0);

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ShiftShareIsOneForSameDirectionAndZeroForOpposed(bool opposes, double expected) =>
        Assert.Equal(expected, DimPairScore.ShiftShare(opposes));

    [Theory]
    [InlineData(3000, 3000, 0.5000000000)]
    [InlineData(3000, 4242.640687119285, 0.1285924103)]
    [InlineData(4854.101966249685, 3000, 1)]
    [InlineData(3000, 4854.101966249685, 0.0625)]
    [InlineData(3000, 6000, 0.0161127861)]
    [InlineData(6000, 3000, 0.8741968859)]
    [InlineData(3000, 9000, 0.0005694407)]
    [InlineData(0, 3000, 0)]
    [InlineData(3000, 0, 0)]
    [InlineData(-1, 3000, 0)]
    [InlineData(1, 2.618033988749895, 0.0019531250)]
    [InlineData(2.618033988749895, 1, 0.5000000000)]
    [InlineData(1, 4.23606797749979, 0.0000152588)]
    public void ProportionScoresGoldenDivisionOfWallDistances(double forward, double backward, double expected) =>
        Assert.Equal(expected, DimLineScore.ProportionShare(forward, backward), 9);

    [Fact]
    public void ProportionIsContinuousWithIntermediateValuesAroundGoldenRatio()
    {
        double golden = 1.6180339887498949;
        double previous = DimLineScore.ProportionShare(1000, 1000);
        // Rises strictly up to the golden ratio, falls strictly after it; never jumps to 0 or 1.
        foreach (double ratio in new[] { 1.1, 1.25, 1.4, 1.5, 1.6 })
        {
            double share = DimLineScore.ProportionShare(ratio * 1000, 1000);
            Assert.InRange(share, previous + 1e-6, 1 - 1e-6);
            previous = share;
        }

        Assert.Equal(1, DimLineScore.ProportionShare(golden * 1000, 1000), 9);
        previous = 1;
        foreach (double ratio in new[] { 1.7, 2, 2.6, 3.2, 4.2, 8 })
        {
            double share = DimLineScore.ProportionShare(ratio * 1000, 1000);
            Assert.InRange(share, 1e-9, previous - 1e-6);
            previous = share;
        }
    }

    [Fact]
    public void GateTotalAndFactorsIncludeProportionAndLength()
    {
        DimLineScore merge = new DimLineScore(0, 0, double.PositiveInfinity) with { Proportion = 0.5, Length = 0.5 };
        Assert.Equal(3, merge.Total, 9);
        Assert.Contains("prop=0.5 + len=0.5 + margin=0; rows=0 (not in total)", merge.FormatFactors());
    }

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
        DimPairScore pair = DimPairScore.Calculate(0, rooms: 1, shift: 1) with { Overlap = 0.5 };
        Assert.Equal(3.5, pair.Total, 9);
        Assert.Contains(" + Overlap=0.5 ", pair.ToString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(304.8)]
    [InlineData(1000)]
    public void ProportionIsIndependentOfUnitsAndSensitiveToShiftSide(double scale)
    {
        Assert.Equal(0.9829722808, DimLineScore.ProportionShare(1.5 * scale, scale), 9);
        Assert.Equal(0.0950516635, DimLineScore.ProportionShare(scale, 1.5 * scale), 9);
    }

    [Fact]
    public void FaceUsageIgnoresParentsAndCountsOnlyLiveOtherLines()
    {
        FaceKey a = new(1, 0, 0, 0), b = new(2, 1, 0, 0), c = new(3, 2, 0, 0), d = new(4, 3, 0, 0);
        var usage = new FaceUsage();
        FaceKey[] head = [a, b], partner = [b], third = [a, c, d];
        usage.Add(head);
        usage.Add(partner);
        usage.Add(third);
        Assert.Equal(0.5, usage.CalculateUniqueShare([a, b], head, partner));
        Assert.Equal(0, usage.CalculateUniqueShare([a], head, partner));
        Assert.Equal(0.5, usage.CalculateUniqueShare([c, new(9, 0, 0, 0)], head, partner));
        Assert.Equal(1, usage.CalculateUniqueShare([new(9, 0, 0, 0)], head, partner));
        Assert.Equal(0, usage.CalculateUniqueShare([], head, partner));
        Assert.Equal(0.75, usage.CalculateUniqueShare([a, b, new(9, 0, 0, 0), new(10, 0, 0, 0)], head, partner));
        Assert.Equal(0.25, usage.CalculateUniqueShare([a, c, d, new(9, 0, 0, 0)], head, partner));
        usage.Remove(third);
        Assert.Equal(1, usage.CalculateUniqueShare([a, b], head, partner));
    }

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
    }

    [Fact]
    public void WithScoreCarriesCollisionCountIntoTheScore()
    {
        var line = new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 1, 0, []);
        DimLineScore score = line.WithScore([], collisionCount: 9).Score!.Value;
        Assert.Equal(9, score.CollisionCount);
        Assert.Equal(-1, score.Collision, 9);
    }

    [Fact]
    public void LineTotalSumsOnlyLineShares() =>
        Assert.Equal(0.5 * 2 + 1 + 1, Base.Total, 9);

    [Fact]
    public void HigherTotalWins()
    {
        Assert.Equal(1, DimLineScore.Compare(Base with { Gap = 0.6 }, Base));
        Assert.Equal(-1, DimLineScore.Compare(Base, Base with { Gap = 0.6 }));
    }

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
            "#3>#8 winner 3.1 (gap=0.6 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + len=0 + margin=0; rows=0 (not in total); densityStep ∞) / 3 (gap=0.5 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + len=0 + margin=0; rows=0 (not in total); densityStep ∞) len 6000/3000",
            DimLineScore.FormatComparison(3, 8, "winner", Base with { Gap = 0.6 }, Base, 6000, 3000));

    [Fact]
    public void TraceMarksTie() =>
        Assert.Equal(
            "#3=#8 winner tie Δ0 3 (gap=0.5 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + len=0 + margin=0; rows=0 (not in total); densityStep ∞) / 3 (gap=0.5 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + len=0 + margin=0; rows=0 (not in total); densityStep ∞) len 3000/3000",
            DimLineScore.FormatComparison(3, 8, "winner", Base, Base, 3000, 3000));
}
