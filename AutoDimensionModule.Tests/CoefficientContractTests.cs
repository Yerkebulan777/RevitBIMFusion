using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class CoefficientContractTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(26.909776041774304, 1)]
    [InlineData(148.00376822975866, 0)]
    [InlineData(269.097760417743, -1)]
    [InlineData(1076.391041670972, -1)]
    public void AreaUsesPhysicalSquareFeetRatherThanItsOwnConversionForExpectedValues(double squareFeet, double expected)
    {
        DimLineScore score = DimLineScore.Calculate(500, Math.PI / 4 * squareFeet, new(double.PositiveInfinity, 0));
        Assert.Equal(expected, score.Area, 9);
    }

    [Theory]
    [InlineData("Gap")]
    [InlineData("OwnWall")]
    [InlineData("Area")]
    [InlineData("MeanDensity")]
    [InlineData("Density")]
    [InlineData("Collision")]
    [InlineData("Crowding")]
    public void EachLineCoefficientContributesExactlyOnce(string factor)
    {
        var zero = new DimLineScore(0, 0, 0, CollisionCount: 5);
        DimLineScore score = factor switch
        {
            "Gap" => zero with { Gap = 1 },
            "OwnWall" => zero with { OwnWall = 1 },
            "Area" => zero with { Area = 1 },
            "MeanDensity" => zero with { MeanDensity = 1 },
            "Density" => zero with { DensityStepMm = double.PositiveInfinity },
            "Collision" => zero with { CollisionCount = 0 },
            "Crowding" => zero with { Crowding = 1 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(0, zero.Total);
        Assert.Equal(1, score.Total);
    }

    [Theory]
    [InlineData("Proximity", 0.25)]
    [InlineData("Rooms", 0.25)]
    [InlineData("Shift", 0.25)]
    [InlineData("Overlap", 0.25)]
    [InlineData("Collinearity", 0.25)]
    [InlineData("Common", 0.25)]
    [InlineData("WallBetween", -1)]
    [InlineData("Center", 0.25)]
    public void EachPairCoefficientContributesExactlyOnce(string factor, double expected)
    {
        var zero = new DimPairScore(0, 0, 0);
        DimPairScore score = factor switch
        {
            "Proximity" => zero with { Proximity = 0.25 },
            "Rooms" => zero with { Rooms = 0.25 },
            "Shift" => zero with { Shift = 0.25 },
            "Overlap" => zero with { Overlap = 0.25 },
            "Collinearity" => zero with { Collinearity = 0.25 },
            "Common" => zero with { Common = 0.25 },
            "WallBetween" => zero with { WallBetween = -1 },
            "Center" => zero with { Center = 0.25 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(expected, score.Total);
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(100, -1)]
    [InlineData(300, -1)]
    [InlineData(975, -0.5)]
    [InlineData(1650, 0)]
    [InlineData(2325, 0.5)]
    [InlineData(3000, 1)]
    [InlineData(5000, 1)]
    public void FreshMeasuresGapAndCenterInMillimeters(double gapMm, double expectedGap)
    {
        double gapFt = gapMm / 304.8;
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0,
            [new(new ElementId(1), 148.00376822975866 * Math.PI / 4, new XYZ(0, 5500 / 304.8, 0))]);
        PlanWallAxes.Axis wall = new(new XYZ(-1, Math.Max(gapFt, 0.001 / 304.8), 0), XYZ.BasisX, 12, 100 / 304.8);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter { Faces = _ => [], CollisionCount = 5 }, [], [wall], new TraceIds());

        DimLineScore score = context.PrepareAndScoreLine(line).Score!.Value;

        Assert.Equal(expectedGap, score.Gap, 9);
        Assert.Equal(0, score.Area, 9);
        Assert.Equal(1, score.MeanDensity, 9);
        Assert.Equal(1, score.Density);
        Assert.Equal(1, score.StepDensity);
        Assert.Equal(0, score.Collision);
        Assert.Equal(-4904d / 9000, score.Length, 9);
        Assert.Equal(0, score.Proportion, 9);
        Assert.Equal(0, score.TextMargin, 9);
        Assert.Equal(expectedGap + 2 - 4904d / 9000, score.Total, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(149)]
    [InlineData(150)]
    [InlineData(151)]
    [InlineData(825)]
    [InlineData(1499)]
    [InlineData(1500)]
    [InlineData(1501)]
    [InlineData(2999)]
    [InlineData(3000)]
    [InlineData(3001)]
    [InlineData(10000)]
    public void PairDistancesAreSymmetricAndLineFactorsAreBounded(double distance)
    {
        Assert.Equal(DimPairScore.ProximityShare(distance), DimPairScore.ProximityShare(-distance));
        Assert.Equal(DimPairScore.CollinearityShare(distance, -2000), DimPairScore.CollinearityShare(-distance, -2000));
        Assert.InRange(DimPairScore.ProximityShare(distance), -1, 1);
        Assert.InRange(DimPairScore.CollinearityShare(distance, -2000), -1, 1);
        Assert.InRange(DimLineScore.LengthShare(distance), -1, 1);
        Assert.InRange(DimLineScore.OwnWallShare(distance), -1, 1);
        double proportion = DimLineScore.ProportionShare(distance, 3000);
        Assert.InRange(proportion, -1, 1);
        Assert.InRange(DimLineScore.ProportionShare(3000, distance), -1, 1);
        Assert.Equal(proportion, DimLineScore.ProportionShare(distance * 3, 9000), 9);
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, -0.5)]
    [InlineData(2, 0)]
    [InlineData(3, 0.5)]
    [InlineData(4, 1)]
    public void UniqueShareExcludesBothParentsAndTracksOtherLiveLines(int unique, double expected)
    {
        FaceKey[] faces = [new(1, 0, 0, 0), new(2, 0, 0, 0), new(3, 0, 0, 0), new(4, 0, 0, 0)];
        FaceKey[] left = [faces[0], faces[1]], right = [faces[1], faces[2], faces[3]];
        FaceKey[] other = faces.Skip(unique).ToArray();
        var usage = new FaceUsage();
        usage.Add(left);
        usage.Add(right);
        usage.Add(other);

        Assert.Equal(expected, usage.CalculateUniqueShare(faces, left, right));
        Assert.Equal(expected, usage.CalculateUniqueShare(Enumerable.Reverse(faces).ToArray(), right, left));
        usage.Remove(other);
        Assert.Equal(1, usage.CalculateUniqueShare(faces, left, right));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(4, 0, 0)]
    [InlineData(0, 4, 0)]
    [InlineData(4, 4, 0)]
    [InlineData(4, 4, 1)]
    [InlineData(2, 6, 1)]
    [InlineData(6, 2, 1)]
    [InlineData(4, 6, 2)]
    [InlineData(6, 4, 2)]
    [InlineData(4, 6, 4)]
    public void SharedFacesUsesSmallerParentAndIsIndependentOfOrder(int leftCount, int rightCount, int shared)
    {
        FaceKey[] left = [.. Enumerable.Range(1, leftCount).Select(id => new FaceKey(id, 0, 0, 0))];
        FaceKey[] right = [.. left.Take(shared), .. Enumerable.Range(100, rightCount - shared).Select(id => new FaceKey(id, 0, 0, 0))];
        double expected = Math.Min(leftCount, rightCount) == 0 ? 0 : 2 * ((double)shared / Math.Min(leftCount, rightCount)) - 1;
        Assert.Equal(expected, DimPairScore.SharedFacesShare(left, right));
        Assert.Equal(expected, DimPairScore.SharedFacesShare(Enumerable.Reverse(right).ToArray(), Enumerable.Reverse(left).ToArray()));
    }

    [Theory]
    [InlineData(250, -1)]
    [InlineData(250.4, -1)]
    [InlineData(250.6, -0.996)]
    [InlineData(499.4, -0.004)]
    [InlineData(500.5, 0.004)]
    [InlineData(750, 1)]
    public void AbsoluteMarginUsesWholeMillimeters(double gapMm, double expected)
    {
        Assert.Equal(expected, PairTextPacking.CalculateAbsoluteMargin(Text(gapMm, 1, 1)), 9);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(250, 250, 0)]
    [InlineData(750.4, 250, 0.9984012789768)]
    [InlineData(750.5, 250, 1)]
    [InlineData(750.6, 250, 1)]
    [InlineData(250, 750.4, 0)]
    public void TextAtBufferCapEqualsOpenSpaceWithNonDefaultSettings(double maximum, double minimum, double expected)
    {
        double savedMin = DimensionThresholds.PairWallBufferMinMm;
        double savedMax = DimensionThresholds.PairWallBufferMaxMm;
        try
        {
            DimensionThresholds.PairWallBufferMinMm = minimum;
            DimensionThresholds.PairWallBufferMaxMm = maximum;
            double cap = Math.Max(minimum, maximum);
            PairTextPacking.Result capped = Text(cap, 5, -1);
            Assert.Equal(expected, PairTextPacking.CalculateAbsoluteMargin(capped), 9);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMinMm = savedMin;
            DimensionThresholds.PairWallBufferMaxMm = savedMax;
        }
    }

    [Theory]
    [InlineData(750.4)]
    [InlineData(750.5)]
    [InlineData(750.6)]
    public void ActualPackingAtCapMatchesUnobstructedPacking(double maximum)
    {
        double saved = DimensionThresholds.PairWallBufferMaxMm;
        try
        {
            DimensionThresholds.PairWallBufferMaxMm = maximum;
            double[] references = [-10, 0, 0.01, 0.02, 0.03, 0.04, 10];
            var frame = new PairTextPacking.Frame(new(1, 0), new(0, 1), 0);
            var metrics = new LabelMetrics(0.1, 0.3) { GlyphLift = 0.03 };
            int[] characters = [3, 3, 3, 3, 3, 3];
            var packing = new PairTextPacking();
            PairTextPacking.Result open = packing.EvaluateAvailableSpace(references, frame, metrics, [], characters);
            PairTextPacking.Result capped = packing.EvaluateAvailableSpace(references, frame, metrics, [new(new(-100, 100), new(100, 100))], characters);

            Assert.Equal(5, capped.Rows);
            Assert.Equal(-1, capped.DensityRows);
            Assert.Equal(PairTextPacking.CalculateAbsoluteMargin(open), PairTextPacking.CalculateAbsoluteMargin(capped), 9);
            Assert.InRange(PairTextPacking.CalculateAbsoluteMargin(capped), 0.99, 1);
        }
        finally
        {
            DimensionThresholds.PairWallBufferMaxMm = saved;
        }
    }

    [Theory]
    [InlineData(0, 750, 600, 0.5)]
    [InlineData(0, 1500, 600, 0)]
    [InlineData(0, 4000, 600, -1)]
    [InlineData(10000, 4000, 600, 1)]
    [InlineData(0, 4000, 0, 1)]
    [InlineData(0, 4000, 1200, 1)]
    [InlineData(0, 4000, -1, 1)]
    [InlineData(0, 4000, 1201, 1)]
    [InlineData(0, 4000, 0.49, 1)]
    [InlineData(0, 4000, 0.51, -1)]
    [InlineData(0, 4000, 1199.49, -1)]
    [InlineData(0, 4000, 1199.51, 1)]
    public void WallBetweenUsesStrictRoundedStripAndIsIndependentOfParentOrderAndRotation(
        double startMm, double lengthMm, double offsetMm, double expected)
    {
        foreach (XYZ direction in new[] { XYZ.BasisX, XYZ.BasisY, new XYZ(0.6, 0.8, 0) })
        {
            XYZ normal = new(-direction.Y, direction.X, 0);
            var first = new RoomLineCornerJoin.AxisSpan(direction, normal, 0, 3000 / 304.8, 0);
            var second = first with { PerpOffset = 1200 / 304.8 };
            PlanWallAxes.Axis[] walls = [new(direction * (startMm / 304.8) + normal * (offsetMm / 304.8), direction, lengthMm / 304.8, 0)];

            Assert.Equal(expected, PlanWallAxes.CalculateWallSeparationScore(first, second, walls), 9);
            Assert.Equal(expected, PlanWallAxes.CalculateWallSeparationScore(second, first, walls), 9);
            Assert.Equal(expected, PlanWallAxes.CalculateWallSeparationScore(first.Reversed, second.Reversed, walls), 9);
        }
    }

    [Theory]
    [InlineData(600, 1.0 / 3)]
    [InlineData(1100, 0)]
    public void WallBetweenUnionsOverlapsAndDoesNotCountDuplicateWalls(int secondLengthMm, double expected)
    {
        var first = new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, 3000 / 304.8, 0);
        var second = first with { PerpOffset = 1200 / 304.8 };
        var left = new PlanWallAxes.Axis(new XYZ(0, 600 / 304.8, 0), XYZ.BasisX, 600 / 304.8, 0);
        var right = left with { Start = new XYZ(400 / 304.8, 600 / 304.8, 0), Length = secondLengthMm / 304.8 };
        Assert.Equal(expected, PlanWallAxes.CalculateWallSeparationScore(first, second, [left, right, left, right]), 9);
        Assert.Equal(expected, PlanWallAxes.CalculateWallSeparationScore(second, first, [right, left]), 9);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void WallBetweenBonusAndPenaltyAreAppliedBeforePairMinimum(double wallBetween, bool rejected)
    {
        using var minimums = PairMinScoreScope.Legacy();
        var line = new DimLineScore(1, 1, double.PositiveInfinity);
        var pair = new DimPairScore(1, 1, 1) { Overlap = 1, WallBetween = wallBetween };
        Assert.Equal(4 + wallBetween, pair.Total);
        Assert.Equal(rejected, RoomLineMerger.GetScoreRejectionReason(line with { Length = 2.5 }, pair) is not null);
    }
    private static PairTextPacking.Result Text(double gapMm, int rows, double density)
        => new(rows, density) { Space = new(gapMm / 304.8 + 1, 1, null) };
}
