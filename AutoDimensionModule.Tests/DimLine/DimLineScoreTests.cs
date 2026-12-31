using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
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
    public void PairCenterIsOneUpTo500AndMinusOneAtFiveMetres()
    {
        Assert.Equal(1, DimPairScore.CenterShare(0));
        Assert.Equal(1, DimPairScore.CenterShare(500));
        Assert.Equal(0.5, DimPairScore.CenterShare(1625), 9);
        Assert.Equal(0, DimPairScore.CenterShare(2750), 9);
        Assert.Equal(-1, DimPairScore.CenterShare(5000));
        Assert.Equal(-1, DimPairScore.CenterShare(6000));
    }

    [Theory]
    [InlineData(new double[0], 0)]
    [InlineData(new double[] { 0 }, 0)]
    [InlineData(new double[] { 0, 550, 1100 }, 0)] // mean 550 mm, the midpoint
    [InlineData(new double[] { 0, 40, 1100 }, 0)] // uneven 40 + 1060, mean still 550 mm
    [InlineData(new double[] { 0, 100, 200 }, -1)] // mean 100 mm
    [InlineData(new double[] { 0, 20, 100 }, -1)] // below the worst
    [InlineData(new double[] { 0, 500, 1000 }, -1d / 9)] // mean 500 mm
    [InlineData(new double[] { 0, 1000, 2000 }, 1)] // mean 1000 mm
    [InlineData(new double[] { 0, 3000 }, 1)] // above the best
    [InlineData(new double[] { 1550, 0, 775 }, 0.5)] // mean 775 mm; order does not matter
    [InlineData(new double[] { 0, 0, 1000 }, 1)] // coincident faces place no dimension: one 1000 mm segment
    [InlineData(new double[] { 0, 10, 1000 }, 1)] // a segment under MinDimensionMm is not placed either
    [InlineData(new double[] { 0, 10 }, 0)] // nothing placed
    public void MeanDensityRampsWithMeanSegmentLength(double[] alongMm, double expected)
        => Assert.Equal(expected, DimLineScore.MeanSegmentShare(DimensionReferenceDensity.MeasureSpacing(alongMm).MeanSegmentMm), 9);

    [Fact]
    public void MissingSegmentsAreNeutralButLongSegmentsKeepTheirBonus()
    {
        foreach (double[] faces in new double[][] { [], [15], [0, 0], [0, 29, 58], [0, 29.49] })
        {
            DimLineScore score = OfFaces(faces);
            Assert.Equal(0, score.StepDensity);
            Assert.Equal(0, score.MeanDensity);
        }

        Assert.Equal(-14d / 15, OfFaces([0, 29.5]).StepDensity, 9);
        Assert.Equal(1, OfFaces([0, 601]).StepDensity);
        Assert.Equal(1, OfFaces([0, 1000]).MeanDensity);
    }

    [Fact]
    public void CalculateTakesMeanDensityFromTheMeasuredFaces()
        => Assert.Equal(-1d / 9, DimLineScore.Calculate(500, null, DimensionReferenceDensity.MeasureSpacing([0, 500, 1000])).MeanDensity, 9);

    [Fact]
    public void MeanDensityFollowsCustomThresholdsAndSurvivesInvalidOnes()
    {
        double originalWorst = DimensionThresholds.MeanSegmentWorstMm;
        double originalBest = DimensionThresholds.MeanSegmentBestMm;
        try
        {
            DimensionThresholds.MeanSegmentWorstMm = 0;
            DimensionThresholds.MeanSegmentBestMm = 2000;
            Assert.Equal(-0.5, DimLineScore.MeanSegmentShare(500), 9);

            DimensionThresholds.MeanSegmentWorstMm = 800;
            DimensionThresholds.MeanSegmentBestMm = 400;
            Assert.InRange(DimLineScore.MeanSegmentShare(500), -1, 1);
        }
        finally
        {
            DimensionThresholds.MeanSegmentWorstMm = originalWorst;
            DimensionThresholds.MeanSegmentBestMm = originalBest;
        }
    }

    [Theory]
    [InlineData(double.PositiveInfinity, 1)]
    [InlineData(200, 1)]
    [InlineData(175, 1)]
    [InlineData(100, 0)]
    [InlineData(62.5, -0.5)]
    [InlineData(25, -1)]
    [InlineData(24, -1)]
    [InlineData(10, -1)]
    public void DensityRampsFromMinusOneAt25ToOneAt175(double densityStepMm, double expected)
    {
        Assert.Equal(expected, new DimLineScore(0, 0, densityStepMm).StepDensity, 9);
    }

    [Fact]
    public void DenseClusterOnLongLineIsCritical()
    {
        DimLineScore score = OfFaces(Row(6000, 100, 4).Prepend(0).Append(12000));
        Assert.Equal(3, score.CrowdedCount);
        Assert.Equal(300d / 9, score.DensityStepMm, 9);
        Assert.Equal(-8d / 9, score.StepDensity, 9);
    }

    [Fact]
    public void LongTailsDoNotChangeDensity()
    {
        DimLineScore alone = OfFaces(Row(0, 300, 4));
        DimLineScore tails = OfFaces(Row(0, 300, 4).Prepend(-5000).Append(5900));
        Assert.Equal(100, alone.DensityStepMm, 9);
        Assert.Equal(0, alone.StepDensity, 9);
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
    [InlineData(0, 0)]
    [InlineData(1, -0.2)]
    [InlineData(3, -0.6)]
    [InlineData(5, -1)]
    [InlineData(9, -1)]
    public void CollisionIsZeroAt0AndMinusOneFrom5BlockingHits(int collisions, double expected) =>
        Assert.Equal(expected, Of(collisions: collisions).Collision, 9);

    [Theory]
    [InlineData(false, false, false, -1)]
    [InlineData(true, false, false, 0.5)]
    [InlineData(false, true, false, 0.5)]
    [InlineData(true, true, false, 0.5)]
    [InlineData(true, true, true, 1)]
    public void RoomsShareByPairRooms(bool leftHasRoom, bool rightHasRoom, bool sharesRoom, double expected) =>
        Assert.Equal(expected, DimPairScore.RoomsShare(leftHasRoom, rightHasRoom, sharesRoom));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1000, 1)]
    [InlineData(5500, 0)]
    [InlineData(10000, -1)]
    [InlineData(25000, -1)]
    public void RoomsShareOfDifferentRoomsFollowsCenterDistance(double distanceMm, double expected) =>
        Assert.Equal(expected, DimPairScore.RoomsShare(true, true, false, distanceMm), 9);

    private static DimLine LineWithRooms(params RoomRef[] rooms) => new(new XYZ(1, 0, 0), new XYZ(0, 1, 0), 0, 1, 0, rooms);

    private static RoomRef RoomAt(int id, double xMm) => new(new ElementId(id), 10) { Center = new XYZ(UnitManager.MmToFoot(xMm), 0, 0) };

    [Fact]
    public void RoomCenterDistanceIsMinimumOverRoomPairs()
    {
        DimLine left = LineWithRooms(RoomAt(1, 0), RoomAt(2, 8000));
        DimLine right = LineWithRooms(RoomAt(3, 10000));
        Assert.Equal(2000, RoomMergePair.MeasureRoomCenterDistanceMm(left, right));
    }

    [Fact]
    public void RoomCenterDistanceIsNullWhenAnyCenterIsMissing()
    {
        DimLine left = LineWithRooms(RoomAt(1, 0), new RoomRef(new ElementId(2), 10));
        DimLine right = LineWithRooms(RoomAt(3, 1000));
        Assert.Null(RoomMergePair.MeasureRoomCenterDistanceMm(left, right));
    }

    [Theory]
    [InlineData(1000, 1)]
    [InlineData(3250.5, 0.499888888888889)]
    [InlineData(5500, 0)]
    [InlineData(10000, -1)]
    public void RoomsShareUsesLineMidpointWhenOnlyOneLineHasRooms(double distanceMm, double expected)
    {
        DimLine line = LineWithRooms() with { AlongMin = UnitManager.MmToFoot(3000), AlongMax = UnitManager.MmToFoot(5000) };
        DimLine rooms = LineWithRooms(RoomAt(1, 4000 + distanceMm + 1000), RoomAt(2, 4000 + distanceMm));

        Assert.Equal(expected, MergePairFactors.Of(line, rooms).Rooms, 9);
        Assert.Equal(expected, MergePairFactors.Of(rooms, line).Rooms, 9);
    }

    [Fact]
    public void RoomsShareIgnoresCenterDistanceForSharedRoomOrWhenNeitherLineHasRooms()
    {
        Assert.Equal(1, DimPairScore.RoomsShare(true, true, true, 50000));
        Assert.Equal(-1, DimPairScore.RoomsShare(false, false, false, 50000));
    }

    [Fact]
    public void PairTotalAveragesOnlyPairShares()
    {
        DimPairScore pair = new DimPairScore(Rooms: 1, Shift: 1);
        Assert.Equal(2.0 / 9, pair.Total, 9);
        Assert.Equal("0.22 (Rooms=1 + Overlap=0 + Shift=1 + Collinearity=0 + Common=0 faces=0 bonus=0 supports=[] evidence=0 + EndGap=0 + WallBetween=0 + Duplicates=0 + Center=0)", pair.ToString());
    }

    [Theory]
    [InlineData(1, 0.8, 0.4, null)]
    [InlineData(0.3, 0, 0.39, "pair-score 0.39<0.4 ")]
    [InlineData(0.2, 0.2, 0.4, "line-score 0.22<0.3 ")]
    [InlineData(0.9, 0.9, 0.5, null)]
    public void ScoreBelowMinimumIsRefused(double gap, double mass, double pair, string? whyPrefix)
    {
        using var minimums = PairMinScoreScope.Legacy();
        DimLineScore score = new DimLineScore(gap, 0, CoefficientContractTests.NeutralStepMm, CollisionCount: 0) with { Mass = mass };
        DimPairScore pairScore = Pair(collinearity: pair * 9);
        string? actual = MergeScoreGate.Evaluate(score, pairScore)?.Text;
        if (whyPrefix is null)
        {
            Assert.Null(actual);
        }
        else
        {
            Assert.StartsWith(whyPrefix, actual);
        }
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
    public void TotalAndFactorsIncludeProportionAndMass()
    {
        DimLineScore merge = new DimLineScore(0, 0, double.PositiveInfinity) with { Proportion = 0.5, Mass = 0.5 };
        Assert.Equal(2.0 / 9, merge.Total, 9);
        Assert.Contains("prop=0.5 mass=0.5)", merge.FormatFactors());
        Assert.Contains("; rows=0 (not in total)", merge.FormatFactors());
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
        DimPairScore pair = new DimPairScore(Rooms: 1, Shift: 1) with { Overlap = 0.5 };
        Assert.Equal(2.5 / 9, pair.Total, 9);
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
        DimLine outside = room with { Rooms = [], IsPerimeter = true };
        DimLine merged = FinalCollinearMerge.BuildLine(room, outside, room.Span, [])!;
        Assert.Equal(0, merged.WithScore([], 0).Score!.Value.Area, 9);

        DimLine again = FinalCollinearMerge.BuildLine(merged, outside, merged.Span, [])!;
        Assert.Equal(0, again.WithScore([], 0).Score!.Value.Area, 9);

        DimLine entered = outside with { EnteredRooms = [small] };
        Assert.Equal(0, entered.WithScore([], 0).Score!.Value.Area, 9);
    }

    [Fact]
    public void TrimmedMergedLineScoresOnlyTheRetainedRoomlessPart()
    {
        RoomRef small = new(new ElementId(1), SquareIsoFtSq(1.5));
        DimLine room = new(XYZ.BasisX, XYZ.BasisY, 0, 10, 0, [small]);
        DimLine outside = room with { AlongMin = 10, AlongMax = 20, Rooms = [], IsPerimeter = true };
        DimLine joined = FinalCollinearMerge.BuildLine(room, outside, room.Span with { AlongMax = 20 }, [])!;

        Assert.Equal(0, joined.WithScore([], 0).Score!.Value.Area, 9);
        Assert.Equal(-1, (joined with { AlongMax = 10 }).WithScore([], 0).Score!.Value.Area, 9);
        Assert.Equal(0, (joined with { AlongMin = 9, AlongMax = 11 }).WithScore([], 0).Score!.Value.Area, 9);

        DimLine trimmed = joined with { AlongMax = 10 };
        DimLine again = FinalCollinearMerge.BuildLine(trimmed, room, room.Span, [])!;
        Assert.Equal(-1, again.WithScore([], 0).Score!.Value.Area, 9);

        DimLine reversedOutside = outside with { Direction = XYZ.BasisX.Negate(), AlongMin = -20, AlongMax = -10 };
        DimLine reversed = FinalCollinearMerge.BuildLine(room, reversedOutside, room.Span with { AlongMax = 20 }, [])!;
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
    public void LineTotalAveragesThreeEqualGroups() =>
        Assert.Equal((0.5 * 2 + 1) / 9, Base.Total, 9);

    [Fact]
    public void ThreeGroupsAreEachAverageOfThreeFactors()
    {
        DimLineScore score = new DimLineScore(Gap: 0.6, Area: 0.3, DensityStepMm: 175, Crowding: -0.3)
        {
            OwnWall = 0.9,
            CollisionCount = 0,
            MeanDensity = 0.3,
            Proportion = 0.6,
            Mass = -0.3,
        };
        Assert.Equal((0.9 + 0 - 0.3) / 3, score.Placement, 9);
        Assert.Equal((0.3 + 0.6 - 0.3) / 3, score.Context, 9);
        Assert.Equal((0.6 + 0.3 + 1.0) / 3, score.Density, 9);
        Assert.Equal((score.Placement + score.Context + score.Density) / 3, score.Total, 9);
    }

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
        Assert.Equal(0, DimLineScore.Compare(Base with { Gap = 0.52 }, Base));
    }

    [Fact]
    public void CompactStringShowsThreeGroupsWithoutRowsOrInfiniteDensityStep()
    {
        DimLineScore score = new DimLineScore(0.5, 0.25, double.PositiveInfinity, Crowding: -0.5)
        {
            OwnWall = 0.75,
            MeanDensity = 0.5,
            Proportion = 0.25,
            Mass = -0.5,
            DensityRows = 2,
        };
        Assert.Equal("0.25 (pl=0.08[o=0.75 cl=0 cr=-0.5] ctx=0[a=0.25 p=0.25 m=-0.5] dn=0.67[g=0.5 md=0.5 sd=1])", score.ToCompactString());

        DimLineScore critical = score with { DensityStepMm = 20, CrowdedCount = 2, LineCrossings = 1 };
        Assert.Equal("0.01 (pl=0.02[o=0.75 cl=-0.2 cr=-0.5] ctx=0[a=0.25 p=0.25 m=-0.5] dn=0[g=0.5 md=0.5 sd=-1] crowded=2 cross=1)", critical.ToCompactString());

        DimLineScore blocked = critical with { CollisionCount = 2, CrossingWalls = 2 };
        Assert.Equal("0.01 (pl=0.02[o=0.75 cl=-0.2 cr=-0.5] ctx=0[a=0.25 p=0.25 m=-0.5] dn=0[g=0.5 md=0.5 sd=-1] crowded=2 cross=1 hits=2 walls=2)", blocked.ToCompactString());
    }

    [Fact]
    public void MergeUpperBoundReachesTheCeilingBecauseCollisionIsOptimistic()
        => Assert.Equal(DimLineScore.Ceiling, DimLineScore.MergeUpperBound(1, 1, 1, 1).Total, 9);
}
