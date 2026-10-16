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
    [InlineData(0, 0)]
    [InlineData(26.909776041774304, 0)]
    [InlineData(148.00376822975866, 0.5)]
    [InlineData(269.097760417743, 1)]
    [InlineData(1076.391041670972, 1)]
    public void AreaUsesPhysicalSquareFeetRatherThanItsOwnConversionForExpectedValues(double squareFeet, double expected)
    {
        DimLineScore score = DimLineScore.Of(500, Math.PI / 4 * squareFeet, 0.5, new(double.PositiveInfinity, 0));
        Assert.Equal(expected, score.Area, 9);
    }

    [Theory]
    [InlineData("Gap")]
    [InlineData("Area")]
    [InlineData("Center")]
    [InlineData("Density")]
    [InlineData("Collision")]
    public void EachLineCoefficientContributesExactlyOnce(string factor)
    {
        var zero = new DimLineScore(0, 0, 0, 0, CrowdedCount: 1, CollisionCount: 10);
        DimLineScore score = factor switch
        {
            "Gap" => zero with { Gap = 1 },
            "Area" => zero with { Area = 1 },
            "Center" => zero with { Center = 1 },
            "Density" => zero with { CrowdedCount = 0 },
            "Collision" => zero with { CollisionCount = 0 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(0, zero.Total);
        Assert.Equal(1, score.Total);
    }

    [Theory]
    [InlineData("Proximity", 0.25)]
    [InlineData("Rooms", 0.25)]
    [InlineData("Shift", 0.25)]
    [InlineData("Proportion", 0.25)]
    [InlineData("Unique", -0.25)]
    [InlineData("Overlap", 0.25)]
    [InlineData("Length", 0.25)]
    [InlineData("TextMargin", -0.25)]
    [InlineData("OwnWall", -0.25)]
    [InlineData("Collinearity", 0.25)]
    [InlineData("SharedFaces", 0.25)]
    [InlineData("WallBetween", -1)]
    [InlineData("ReachShare", 0.25)]
    [InlineData("DensityRows", 0)]
    public void EachPairCoefficientContributesExactlyOnceExceptLoggedRows(string factor, double expected)
    {
        var zero = new DimPairScore(0, 0, 0);
        DimPairScore score = factor switch
        {
            "Proximity" => zero with { Proximity = 0.25 },
            "Rooms" => zero with { Rooms = 0.25 },
            "Shift" => zero with { Shift = 0.25 },
            "Proportion" => zero with { Proportion = 0.25 },
            "Unique" => zero with { Unique = -0.25 },
            "Overlap" => zero with { Overlap = 0.25 },
            "Length" => zero with { Length = 0.25 },
            "TextMargin" => zero with { TextMargin = -0.25 },
            "OwnWall" => zero with { OwnWall = -0.25 },
            "Collinearity" => zero with { Collinearity = 0.25 },
            "SharedFaces" => zero with { SharedFaces = 0.25 },
            "WallBetween" => zero with { WallBetween = -1 },
            "ReachShare" => zero with { ReachShare = 0.25 },
            "DensityRows" => zero with { DensityRows = -1 },
            _ => throw new ArgumentOutOfRangeException(nameof(factor)),
        };
        Assert.Equal(expected, score.Total);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(400, 0)]
    [InlineData(1000, 1.0 / 9)]
    [InlineData(2750, 0.5)]
    [InlineData(5000, 1)]
    public void FreshMeasuresGapAndCenterInMillimeters(double gapMm, double expectedGap)
    {
        double gapFt = gapMm / 304.8;
        var line = new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 10, 0,
            [new(new ElementId(1), 148.00376822975866 * Math.PI / 4, new XYZ(0, 5500 / 304.8, 0))]);
        PlanWallAxes.Axis wall = new(new XYZ(-1, gapFt + 100 / 304.8, 0), XYZ.BasisX, 12, 100 / 304.8);
        var context = new DimLineContext(new View(), new DimensionReferenceCounter { Faces = _ => [], CollisionCount = 10 }, [], [wall], new TraceIds());

        DimLineScore score = context.Fresh(line).Score!.Value;

        Assert.Equal(expectedGap, score.Gap, 9);
        Assert.Equal(0.5, score.Area, 9);
        Assert.Equal(0.5, score.Center, 9);
        Assert.Equal(1, score.Density);
        Assert.Equal(0, score.Collision);
        Assert.Equal(expectedGap + 2, score.Total, 9);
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
    public void PairDistanceAndProportionAreSymmetricAndBounded(double distance)
    {
        Assert.Equal(DimPairScore.ProximityShare(distance), DimPairScore.ProximityShare(-distance));
        Assert.Equal(DimPairScore.CollinearityShare(distance, -2000), DimPairScore.CollinearityShare(-distance, -2000));
        Assert.InRange(DimPairScore.ProximityShare(distance), -1, 1);
        Assert.InRange(DimPairScore.CollinearityShare(distance, -2000), 0, 1);
        Assert.InRange(DimPairScore.LengthShare(distance), 0, 1);
        Assert.InRange(DimPairScore.OwnWallShare(distance), -1, 1);
        double proportion = DimPairScore.ProportionShare(distance, 3000);
        Assert.InRange(proportion, 0, 1);
        Assert.Equal(proportion, DimPairScore.ProportionShare(3000, distance), 9);
        Assert.Equal(proportion, DimPairScore.ProportionShare(distance * 3, 9000), 9);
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

        Assert.Equal(expected, usage.UniqueShare(faces, left, right));
        Assert.Equal(expected, usage.UniqueShare(Enumerable.Reverse(faces).ToArray(), right, left));
        usage.Remove(other);
        Assert.Equal(1, usage.UniqueShare(faces, left, right));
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
        double expected = Math.Min(leftCount, rightCount) == 0 ? 0 : (double)shared / Math.Min(leftCount, rightCount);
        Assert.Equal(expected, DimPairScore.SharedFacesShare(left, right));
        Assert.Equal(expected, DimPairScore.SharedFacesShare(Enumerable.Reverse(right).ToArray(), Enumerable.Reverse(left).ToArray()));
    }

    [Theory]
    [InlineData(100, 100, 100, 0)]
    [InlineData(101, 100, 200, 1)]
    [InlineData(99, 100, 200, -0.5)]
    [InlineData(100, 200, 100, 0)]
    [InlineData(749, double.PositiveInfinity, double.PositiveInfinity, -0.5)]
    [InlineData(750, double.PositiveInfinity, double.PositiveInfinity, 0)]
    [InlineData(751, double.PositiveInfinity, double.PositiveInfinity, 0)]
    public void TextMarginComparesWholeMillimetersAgainstWorseParent(double joinedGap, double leftGap, double rightGap, double expected)
    {
        PairTextPacking.Result joined = Text(joinedGap, 4, -0.5);
        PairTextPacking.Result left = Text(leftGap, 1, 1), right = Text(rightGap, 1, 1);
        Assert.Equal(expected, PairTextPacking.MarginShare(joined, left, right));
        Assert.Equal(expected, PairTextPacking.MarginShare(joined, right, left));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(250, 0, 0)]
    [InlineData(750.4, 250, 0)]
    [InlineData(750.5, 250, 0)]
    [InlineData(750.6, 250, 0)]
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
            PairTextPacking.Result joined = Text(cap, 5, -1);
            PairTextPacking.Result open = Text(double.PositiveInfinity, 1, 1);
            Assert.Equal(expected, PairTextPacking.MarginShare(joined, open, open));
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
            var metrics = new LabelMetrics(0.1, 0.3) { TextOffset = 0.03 };
            int[] characters = [3, 3, 3, 3, 3, 3];
            var packing = new PairTextPacking();
            PairTextPacking.Result open = packing.Evaluate(references, frame, metrics, [], characters);
            PairTextPacking.Result capped = packing.Evaluate(references, frame, metrics, [new(new(-100, 100), new(100, 100))], characters);

            Assert.Equal(5, capped.Rows);
            Assert.Equal(-1, capped.DensityRows);
            Assert.Equal(0, PairTextPacking.MarginShare(capped, open, open));
            Assert.Equal(0, PairTextPacking.MarginShare(open, capped, capped));
        }
        finally
        {
            DimensionThresholds.PairWallBufferMaxMm = saved;
        }
    }

    [Theory]
    [InlineData(0, 1000, 600, 0)]
    [InlineData(0, 1000.49, 600, 0)]
    [InlineData(0, 1000.51, 600, -1)]
    [InlineData(0, 4000, 600, -1)]
    [InlineData(10000, 4000, 600, 0)]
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

            Assert.Equal(expected, PlanWallAxes.WallBetweenShare(first, second, walls));
            Assert.Equal(expected, PlanWallAxes.WallBetweenShare(second, first, walls));
            Assert.Equal(expected, PlanWallAxes.WallBetweenShare(first.Reversed, second.Reversed, walls));
        }
    }

    [Theory]
    [InlineData(600, 0)]
    [InlineData(601, -1)]
    public void WallBetweenUnionsOverlapsAndDoesNotCountDuplicateWalls(int secondLengthMm, double expected)
    {
        var first = new RoomLineCornerJoin.AxisSpan(XYZ.BasisX, XYZ.BasisY, 0, 3000 / 304.8, 0);
        var second = first with { PerpOffset = 1200 / 304.8 };
        var left = new PlanWallAxes.Axis(new XYZ(0, 600 / 304.8, 0), XYZ.BasisX, 600 / 304.8, 0);
        var right = left with { Start = new XYZ(400 / 304.8, 600 / 304.8, 0), Length = secondLengthMm / 304.8 };
        Assert.Equal(expected, PlanWallAxes.WallBetweenShare(first, second, [left, right, left, right]));
        Assert.Equal(expected, PlanWallAxes.WallBetweenShare(second, first, [right, left]));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(1, false)]
    public void WallBetweenBonusAndPenaltyAreAppliedBeforePairMinimum(double wallBetween, bool rejected)
    {
        var line = new DimLineScore(1, 1, 1, double.PositiveInfinity);
        var pair = new DimPairScore(1, 1, 1) { Length = 1, Overlap = 1, WallBetween = wallBetween };
        Assert.Equal(5 + wallBetween, pair.Total);
        Assert.Equal(rejected, RoomLineMerger.ScoreMiss(line, pair, 0) is not null);
    }
    private static PairTextPacking.Result Text(double gapMm, int rows, double density)
        => new(rows, density) { Space = new(gapMm / 304.8 + 1, 1, null) };
}
