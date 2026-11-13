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
        => DimLineScore.Calculate(wallGapMm, isoFtSq is double iso ? [iso] : null, DimensionReferenceDensity.MeasureSpacing([])) with { CollisionCount = collisions };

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
    public void AreaRampsBetweenSquaresAndIsMaximalWithoutRooms()
    {
        Assert.Equal(1, Of().Area);
        Assert.Equal(-1, Of(isoFtSq: SquareIsoFtSq(1.5)).Area, 9);
        Assert.Equal(1, Of(isoFtSq: SquareIsoFtSq(15)).Area, 9);
        Assert.Equal(-1, Of(isoFtSq: SquareIsoFtSq(0)).Area, 9);
        Assert.Equal(0, Of(isoFtSq: SquareIsoFtSq(8.25)).Area, 9);
        Assert.Equal(1, Of(isoFtSq: SquareIsoFtSq(100)).Area, 9);
    }

    [Fact]
    public void AreaAveragesPerRoomSharesNotAreas()
    {
        DimLineScore score = DimLineScore.Calculate(500, [SquareIsoFtSq(1), SquareIsoFtSq(30)], DimensionReferenceDensity.MeasureSpacing([]));
        Assert.Equal(0, score.Area, 9);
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
    public void MeanDensityRampsFromBestToWorstFacesPerMeter()
    {
        Assert.Equal(1, DimLineScore.MeanDensityShare(1, 1000));
        Assert.Equal(1, DimLineScore.MeanDensityShare(1, 2000));
        Assert.Equal(1, DimLineScore.MeanDensityShare(0, 5000));
        Assert.Equal(-1, DimLineScore.MeanDensityShare(10, 1000));
        Assert.Equal(-1, DimLineScore.MeanDensityShare(15, 1000));
        Assert.Equal(0, DimLineScore.MeanDensityShare(22, 4000), 9);
    }

    [Fact]
    public void MeanDensityRampsAccordingToCustomThreshold()
    {
        double originalBest = DimensionThresholds.MeanDensityBestFacesPerMeter;
        double originalWorst = DimensionThresholds.MeanDensityWorstFacesPerMeter;
        try
        {
            DimensionThresholds.MeanDensityBestFacesPerMeter = 0.5;
            DimensionThresholds.MeanDensityWorstFacesPerMeter = 5.0;
            Assert.Equal(1, DimLineScore.MeanDensityShare(1, 2000));
            Assert.Equal(-1, DimLineScore.MeanDensityShare(5, 1000));
            Assert.Equal(0, DimLineScore.MeanDensityShare(11, 4000), 9);
        }
        finally
        {
            DimensionThresholds.MeanDensityBestFacesPerMeter = originalBest;
            DimensionThresholds.MeanDensityWorstFacesPerMeter = originalWorst;
        }
    }

    [Fact]
    public void MeanDensityGracefullyHandlesInvalidAndEdgeCaseThresholds()
    {
        double originalBest = DimensionThresholds.MeanDensityBestFacesPerMeter;
        double originalWorst = DimensionThresholds.MeanDensityWorstFacesPerMeter;
        try
        {
            DimensionThresholds.MeanDensityBestFacesPerMeter = 5.0;
            DimensionThresholds.MeanDensityWorstFacesPerMeter = 2.0;
            double score = DimLineScore.MeanDensityShare(5, 1000);
            Assert.False(double.IsNaN(score));
            Assert.False(double.IsInfinity(score));

            DimensionThresholds.MeanDensityBestFacesPerMeter = -1.0;
            DimensionThresholds.MeanDensityWorstFacesPerMeter = 5.0;
            Assert.Equal(1, DimLineScore.MeanDensityShare(0, 1000));

            Assert.Equal(1, DimLineScore.MeanDensityShare(5, 0));
            Assert.Equal(1, DimLineScore.MeanDensityShare(5, -100));
        }
        finally
        {
            DimensionThresholds.MeanDensityBestFacesPerMeter = originalBest;
            DimensionThresholds.MeanDensityWorstFacesPerMeter = originalWorst;
        }
    }

    [Theory]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(600, 1)]
    [InlineData(500, 1)]
    [InlineData(275, 0)]
    [InlineData(100, -7.0 / 9)]
    [InlineData(50, -1)]
    [InlineData(49, -1)]
    [InlineData(10, -1)]
    public void DensityRampsFromMinusOneAt50ToOneAt500(double densityStepMm, double expected)
    {
        Assert.Equal(expected, new DimLineScore(0, 0, densityStepMm).StepDensity, 9);
    }

    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(6000, 100, 4).Prepend(0).Append(12000));
        Assert.Equal(3, score.CrowdedCount);
        Assert.Equal(100, score.DensityStepMm, 9);
        Assert.Equal(-7.0 / 9, score.StepDensity, 9);
    }

    [Fact]
    public void LongTailsDoNotChangeDensity()
    {
        DimLineScore alone = OfFaces(Row(0, 300, 4));
        DimLineScore tails = OfFaces(Row(0, 300, 4).Prepend(-5000).Append(5900));
        Assert.Equal(1.0 / 9, alone.StepDensity, 9);
        Assert.Equal(alone.StepDensity, tails.StepDensity, 9);
    }

    [Theory]
    [InlineData(0, -0.5)]
    [InlineData(1000, -0.5)]
    [InlineData(5500, 0)]
    [InlineData(10000, 0.5)]
    [InlineData(12000, 0.5)]
    public void MassForBrickworkHalvesTheLengthRamp(double lengthMm, double expected) =>
        Assert.Equal(expected, DimLineScore.MassShare(lengthMm, BoundaryWeight.Brickwork), 9);

    [Theory]
    [InlineData((int)BoundaryWeight.Insulation, 1)]
    [InlineData((int)BoundaryWeight.RoomHole, 0.5)]
    [InlineData((int)BoundaryWeight.Brickwork, 0)]
    [InlineData((int)BoundaryWeight.Auxiliary, -0.5)]
    [InlineData((int)BoundaryWeight.Invisible, -1)]
    [InlineData(0, -1)]
    public void WeightShareRampsLinearlyFromInvisibleToInsulation(int weight, double expected) =>
        Assert.Equal(expected, DimLineScore.WeightShare((BoundaryWeight)weight), 9);

    [Fact]
    public void MassAveragesLengthAndWeightShares()
    {
        Assert.Equal(-7d / 18, DimLineScore.MassShare(2000, BoundaryWeight.Brickwork), 9);
        Assert.Equal(0, DimLineScore.MassShare(10000, BoundaryWeight.Invisible), 9);
        Assert.Equal(0, DimLineScore.MassShare(1000, BoundaryWeight.Insulation), 9);
        Assert.Equal(1, DimLineScore.MassShareBound(10000), 9);
        Assert.Equal(0, DimLineScore.MassShareBound(1000), 9);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0.8)]
    [InlineData(3, 0.4)]
    [InlineData(5, 0)]
    [InlineData(9, -0.8)]
    [InlineData(10, -1)]
    [InlineData(12, -1)]
    public void CollisionIsOneAt0ZeroAt5AndMinusOneFrom10(int collisions, double expected) =>
        Assert.Equal(expected, Of(collisions: collisions).Collision, 9);

    [Theory]
    [InlineData(false, false, false, -1)]
    [InlineData(true, false, false, 0)]
    [InlineData(false, true, false, 0)]
    [InlineData(true, true, false, 0.5)]
    [InlineData(true, true, true, 1)]
    public void RoomsShareByPairRooms(bool leftHasRoom, bool rightHasRoom, bool sharesRoom, double expected) =>
        Assert.Equal(expected, DimPairScore.RoomsShare(leftHasRoom, rightHasRoom, sharesRoom));

    [Fact]
    public void PairTotalSumsOnlyPairShares()
    {
        DimPairScore pair = DimPairScore.Calculate(rooms: 1, shift: 1);
        Assert.Equal(2, pair.Total, 9);
        Assert.Equal("2 (Rooms=1 + Overlap=0 + Shift=1 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + Unique=0 + WallBetween=0 + Duplicates=0 + Center=0)", pair.ToString());
    }

    [Theory]
    [InlineData(2.49, 0, 7, "line-score 2.49<2.5 gap=2.49 + own=0 + area=0 + stepDens=0 + meanDens=0 + clash=0 + prop=0 + mass=0; rows=0 (not in total) short 0.01")]
    [InlineData(2.5, 0, 3.49, "pair-score 3.49<3.5 Rooms=0 + Overlap=0 + Shift=0 + Collinearity=3.49 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + Unique=0 + WallBetween=0 + Duplicates=0 + Center=0 short 0.01")]
    [InlineData(2.5, 1.5, 7, null)]
    [InlineData(2.5, 1.5, 5, null)]
    public void ScoreBelowMinimumIsRefused(double gap, double length, double pair, string? why)
    {
        using var minimums = PairMinScoreScope.Legacy();
        DimLineScore score = new DimLineScore(gap, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 5) with { Mass = length };
        DimPairScore pairScore = Pair(collinearity: pair);
        // line-score дописывает факторы пары; pair-score печатает их сам.
        string? expected = why is null || why.StartsWith("pair-score", StringComparison.Ordinal) ? why : why + " (clash not counted) pair " + pairScore.FormatFactors();
        Assert.Equal(expected, RoomLineMerger.GetScoreRejectionReason(score, pairScore));
    }

    private static DimPairScore Pair(double collinearity = 0) => new DimPairScore(0, 0) with { Collinearity = collinearity };

    [Theory]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork, false, 1)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Brickwork, true, -1)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Insulation, false, 1)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Insulation, true, -1)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Insulation, false, 0)]
    [InlineData((int)BoundaryWeight.Brickwork, (int)BoundaryWeight.Insulation, true, 0)]
    [InlineData((int)BoundaryWeight.Insulation, (int)BoundaryWeight.Auxiliary, false, 0)]
    [InlineData((int)BoundaryWeight.Auxiliary, (int)BoundaryWeight.RoomHole, true, 0)]
    public void ShiftShareScoresSameWeightByDirectionAndDifferentWeightsZero(int leftWeight, int rightWeight, bool opposes, double expected) =>
        Assert.Equal(expected, DimPairScore.ShiftShare((BoundaryWeight)leftWeight, (BoundaryWeight)rightWeight, opposes));

    [Theory]
    [InlineData(3000, 3000, 0)]
    [InlineData(4854.101966249685, 3000, 1)]
    [InlineData(3000, 4854.101966249685, -1)]
    [InlineData(3000, 6000, -1)]
    [InlineData(6000, 3000, 0.587977341)]
    [InlineData(3000, 9000, -1)]
    [InlineData(0, 3000, 0)]
    [InlineData(3000, 0, 0)]
    [InlineData(-1, 3000, 0)]
    [InlineData(1, 2.618033988749895, -1)]
    [InlineData(2.618033988749895, 1, 0.105572809)]
    [InlineData(1, 4.23606797749979, -1)]
    public void ProportionScoresGoldenDivisionOfWallDistances(double forward, double backward, double expected) =>
        Assert.Equal(expected, DimLineScore.ProportionShare(forward, backward), 9);

    [Fact]
    public void ProportionIsContinuousWithIntermediateValuesAroundGoldenRatio()
    {
        double golden = 1.6180339887498949;
        double previous = DimLineScore.ProportionShare(1000, 1000);
        foreach (double ratio in new[] { 1.1, 1.25, 1.4, 1.5, 1.6 })
        {
            double share = DimLineScore.ProportionShare(ratio * 1000, 1000);
            Assert.InRange(share, previous + 1e-6, 1 - 1e-6);
            previous = share;
        }

        Assert.Equal(1, DimLineScore.ProportionShare(golden * 1000, 1000), 9);
        previous = 1;
        foreach (double ratio in new[] { 1.7, 2, 2.6 })
        {
            double share = DimLineScore.ProportionShare(ratio * 1000, 1000);
            Assert.InRange(share, -1, previous - 1e-6);
            previous = share;
        }
    }

    [Fact]
    public void GateTotalAndFactorsIncludeProportionAndMass()
    {
        DimLineScore merge = new DimLineScore(0, 0, double.PositiveInfinity) with { Proportion = 0.5, Mass = 0.5 };
        Assert.Equal(3, merge.Total, 9);
        Assert.Contains("prop=0.5 + mass=0.5; rows=0 (not in total)", merge.FormatFactors());
    }

    [Theory]
    [InlineData(10, 10, 1)]
    [InlineData(5, 10, 0)]
    [InlineData(0, 10, -1)]
    [InlineData(-3, 10, -1)]
    [InlineData(5, 0, -1)]
    public void OverlapShareIsFractionOfShortLine(double overlap, double shortLength, double expected) =>
        Assert.Equal(expected, DimPairScore.OverlapShare(overlap, shortLength), 9);

    [Fact]
    public void PairTotalAndFactorsIncludeOverlap()
    {
        DimPairScore pair = DimPairScore.Calculate(rooms: 1, shift: 1) with { Overlap = 0.5 };
        Assert.Equal(2.5, pair.Total, 9);
        Assert.Contains(" + Overlap=0.5 ", pair.ToString());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(304.8)]
    [InlineData(1000)]
    public void ProportionIsIndependentOfUnitsAndSensitiveToShiftSide(double scale)
    {
        Assert.Equal(0.847213595, DimLineScore.ProportionShare(1.5 * scale, scale), 9);
        Assert.Equal(-0.847213595, DimLineScore.ProportionShare(scale, 1.5 * scale), 9);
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
        Assert.Equal(0, usage.CalculateUniqueShare([a, b], head, partner));
        Assert.Equal(-1, usage.CalculateUniqueShare([a], head, partner));
        Assert.Equal(0, usage.CalculateUniqueShare([c, new(9, 0, 0, 0)], head, partner));
        Assert.Equal(1, usage.CalculateUniqueShare([new(9, 0, 0, 0)], head, partner));
        Assert.Equal(0, usage.CalculateUniqueShare([], head, partner));
        Assert.Equal(0.5, usage.CalculateUniqueShare([a, b, new(9, 0, 0, 0), new(10, 0, 0, 0)], head, partner));
        Assert.Equal(-0.5, usage.CalculateUniqueShare([a, c, d, new(9, 0, 0, 0)], head, partner));
        usage.Remove(third);
        Assert.Equal(1, usage.CalculateUniqueShare([a, b], head, partner));
    }

    [Fact]
    public void WithScoreAveragesOwnedAndEnteredRooms()
    {
        RoomRef small = new(new ElementId(1), 10);
        RoomRef big = new(new ElementId(2), 1000);
        DimLine owned = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [small]);
        DimLine entered = owned with { EnteredRooms = [big] };
        DimLine both = owned with { Rooms = [small, big] };

        DimLineScore scoreEntered = entered.WithScore([], 0).Score!.Value;
        DimLineScore scoreBoth = both.WithScore([], 0).Score!.Value;

        Assert.Equal(scoreBoth.Area, scoreEntered.Area, 9);
    }

    [Fact]
    public void MergedLineAveragesRoomAndNoRoomAndKeepsNoRoomThroughFurtherMerges()
    {
        RoomRef small = new(new ElementId(1), SquareIsoFtSq(1.5));
        DimLine room = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [small]);
        DimLine outside = room with { Rooms = [] };
        DimLine merged = RoomLineMerger.BuildFinalCollinearLine(room, outside, room.Span, [])!;
        Assert.Equal(0, merged.WithScore([], 0).Score!.Value.Area, 9);

        DimLine again = RoomLineMerger.BuildFinalCollinearLine(merged, outside, merged.Span, [])!;
        Assert.Equal(0, again.WithScore([], 0).Score!.Value.Area, 9);

        DimLine entered = outside with { EnteredRooms = [small] };
        Assert.Equal(0, entered.WithScore([], 0).Score!.Value.Area, 9);
    }

    [Fact]
    public void TrimmedMergedLineScoresOnlyTheRetainedRoomlessPart()
    {
        RoomRef small = new(new ElementId(1), SquareIsoFtSq(1.5));
        DimLine room = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [small]);
        DimLine outside = room with { AlongMin = 10, AlongMax = 20, Rooms = [] };
        DimLine joined = RoomLineMerger.BuildFinalCollinearLine(room, outside, room.Span with { AlongMax = 20 }, [])!;

        Assert.Equal(0, joined.WithScore([], 0).Score!.Value.Area, 9);
        Assert.Equal(-1, (joined with { AlongMax = 10 }).WithScore([], 0).Score!.Value.Area, 9);
        Assert.Equal(0, (joined with { AlongMin = 9, AlongMax = 11 }).WithScore([], 0).Score!.Value.Area, 9);

        DimLine trimmed = joined with { AlongMax = 10 };
        DimLine again = RoomLineMerger.BuildFinalCollinearLine(trimmed, room, room.Span, [])!;
        Assert.Equal(-1, again.WithScore([], 0).Score!.Value.Area, 9);

        DimLine reversedOutside = outside with { Direction = XYZ.BasisX.Negate(), AlongMin = -20, AlongMax = -10 };
        DimLine reversed = RoomLineMerger.BuildFinalCollinearLine(room, reversedOutside, room.Span with { AlongMax = 20 }, [])!;
        Assert.Equal(-1, (reversed with { AlongMax = 10 }).WithScore([], 0).Score!.Value.Area, 9);
        Assert.Equal(0, reversed.WithScore([], 0).Score!.Value.Area, 9);
    }

    [Fact]
    public void WithScoreCarriesCollisionCountIntoTheScore()
    {
        var line = new DimLine(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 1, 0, []);
        DimLineScore score = line.WithScore([], collisionCount: 10).Score!.Value;
        Assert.Equal(10, score.CollisionCount);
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
            "#3>#8 winner 3.1 (gap=0.6 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + mass=0; rows=0 (not in total); densityStep ∞) / 3 (gap=0.5 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + mass=0; rows=0 (not in total); densityStep ∞) len 6000/3000",
            DimLineScore.FormatComparison(3, 8, "winner", Base with { Gap = 0.6 }, Base, 6000, 3000));

    [Fact]
    public void TraceMarksTie() =>
        Assert.Equal(
            "#3=#8 winner tie Δ0 3 (gap=0.5 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + mass=0; rows=0 (not in total); densityStep ∞) / 3 (gap=0.5 + own=0 + area=0.5 + stepDens=1 + meanDens=0 + clash=1 + prop=0 + mass=0; rows=0 (not in total); densityStep ∞) len 3000/3000",
            DimLineScore.FormatComparison(3, 8, "winner", Base, Base, 3000, 3000));

    [Fact]
    public void CompactStringShowsShortFactorsWithoutRowsOrInfiniteDensityStep()
    {
        DimLineScore score = new DimLineScore(0.5, 0.25, double.PositiveInfinity, Crowding: -0.5)
        {
            OwnWall = 0.75,
            MeanDensity = 0.5,
            Proportion = 0.25,
            Mass = -0.5,
            DensityRows = 2,
        };
        Assert.Equal("3.25 (g=0.5 o=0.75 a=0.25 sd=1 md=0.5 cl=1 p=0.25 m=-0.5 cr=-0.5)", score.ToCompactString());

        DimLineScore critical = score with { DensityStepMm = 20, CrowdedCount = 2, LineCrossings = 1 };
        Assert.Equal("1.05 (g=0.5 o=0.75 a=0.25 sd=-1 md=0.5 cl=0.8 p=0.25 m=-0.5 cr=-0.5 crowded=2 cross=1)", critical.ToCompactString());

        DimLineScore merge = DimLineScore.CalculateForMerge(3000, 0, 1000) with { Mass = -1 };
        Assert.Equal("2 (g=1 o=0 md=1 cl=1 p=0 m=-1)", merge.ToCompactString());
    }
}
