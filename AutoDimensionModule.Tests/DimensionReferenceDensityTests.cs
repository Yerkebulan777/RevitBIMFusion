using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionReferenceDensityTests
{
    private const double S = 50;

    private static List<double> Faces(params double[] segmentsMm)
    {
        var along = new List<double> { 0 };
        foreach (double segment in segmentsMm)
        {
            along.Add(along[^1] + segment);
        }

        return along;
    }

    private static double StepOf(params double[] segmentsMm) => DimensionReferenceDensity.CalculateSpacingMm(Faces(segmentsMm));

    private static int CrowdedOf(params double[] segmentsMm) => CrowdedAt(Faces(segmentsMm));

    private static int CrowdedAt(IReadOnlyList<double> alongMm) => DimensionReferenceDensity.MeasureSpacing(alongMm, S).CrowdedCount;

    private static DimensionReferenceDensity.Profile ProfileOf(params double[] segmentsMm) => DimensionReferenceDensity.MeasureSpacing(Faces(segmentsMm), S);

    private static double[] RoundTrip(double startMm, params double[] alongMm)
        => [.. alongMm.Select(mm => UnitManager.FootToMm(UnitManager.MmToFoot(startMm + mm)))];

    [Theory]
    [InlineData(new[] { 2000d, 49, 2000 }, 1)]
    [InlineData(new[] { 2000d, 50, 2000 }, 0)]
    [InlineData(new[] { 2000d, 99, 99, 2000 }, 2)]
    [InlineData(new[] { 2000d, 100, 100, 2000 }, 0)]
    [InlineData(new[] { 2000d, 149, 120, 149, 2000 }, 3)]
    [InlineData(new[] { 2000d, 150, 100, 150, 2000 }, 3)]
    [InlineData(new[] { 2000d, 150, 150, 150, 2000 }, 0)]
    [InlineData(new[] { 2000d, 199, 199, 199, 199, 2000 }, 4)]
    [InlineData(new[] { 2000d, 249, 249, 249, 249, 249, 2000 }, 5)]
    [InlineData(new[] { 2000d, 250, 250, 250, 250, 250, 2000 }, 0)]
    [InlineData(new[] { 2000d, 299, 299, 299, 299, 299, 299, 2000 }, 6)]
    [InlineData(new[] { 2000d, 300, 300, 300, 300, 300, 300, 2000 }, 0)]
    [InlineData(new[] { 2000d, 349, 349, 349, 349, 349, 349, 349, 2000 }, 7)]
    [InlineData(new[] { 2000d, 350, 350, 350, 350, 350, 350, 350, 2000 }, 0)]
    public void RowIsDenseOnlyWhenAverageBelowNTimesCriticalStep(double[] segmentsMm, int crowded) =>
        Assert.Equal(crowded, CrowdedOf(segmentsMm));

    [Theory]
    [InlineData(new[] { 2000d, 149, 120, 149, 2000 })]
    [InlineData(new[] { 2000d, 150, 150, 150, 2000 })]
    [InlineData(new[] { 40d, 900, 100, 100, 100 })]
    [InlineData(new[] { 40d })]
    [InlineData(new[] { 300d, 300, 300 })]
    public void StepBelowCriticalMeansCrowded(double[] segmentsMm)
    {
        DimensionReferenceDensity.Profile profile = ProfileOf(segmentsMm);
        Assert.Equal(profile.StepMm < S, profile.CrowdedCount > 0);
    }

    [Fact]
    public void SeparateDenseRowsAdd() => Assert.Equal(4, CrowdedOf(40, 2000, 100, 100, 100, 2000));

    [Fact]
    public void LongDimensionRaisesAverage()
    {
        Assert.Equal(5, CrowdedOf(40, 900, 100, 100, 100));
        Assert.Equal(4, CrowdedOf(40, 1000, 100, 100, 100));
    }

    [Fact]
    public void LongNeighbourIsNotCrowded() => Assert.Equal(3, CrowdedOf(2000, 140, 120, 140, 2000));

    [Fact]
    public void SlidingRowsCoverWholeDenseStretch() => Assert.Equal(8, CrowdedOf(240, 240, 240, 240, 240, 240, 240, 240));

    [Theory]
    [InlineData(0)]
    [InlineData(402.9405)]
    [InlineData(31407.4495)]
    [InlineData(-28638.4565)]
    public void BoundaryHoldsAfterFeetRoundTrip(double startMm)
    {
        Assert.Equal(0, CrowdedAt(RoundTrip(startMm, 0, 150, 300, 450)));
        Assert.Equal(3, CrowdedAt(RoundTrip(startMm, 0, 150, 299, 449)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 3)]
    [InlineData(1, 1)]
    [InlineData(3, 0)]
    [InlineData(4, 4)]
    public void RowPositionOnLineDoesNotMatter(int longBefore, int longAfter)
    {
        double[] Line(params double[] row) => [.. Enumerable.Repeat(1500d, longBefore), .. row, .. Enumerable.Repeat(1500d, longAfter)];

        DimensionReferenceDensity.Profile five = ProfileOf(Line(120, 100, 80, 100, 120));
        Assert.Equal((5, 520d / 25), (five.CrowdedCount, five.StepMm));
        DimensionReferenceDensity.Profile two = ProfileOf(Line(60, 130));
        Assert.Equal((2, 47.5), (two.CrowdedCount, two.StepMm));
    }

    [Fact]
    public void MatchesBruteForceOverEveryRowAndMirror()
    {
        var random = new Random(20261006);
        for (int line = 0; line < 2000; line++)
        {
            double[] segments = new double[random.Next(1, 16)];
            for (int i = 0; i < segments.Length; i++)
            {
                segments[i] = random.Next(4) == 0 ? random.Next(500, 3000) : random.Next(0, 400);
            }

            var crowded = new HashSet<int>();
            double step = double.PositiveInfinity;
            for (int n = 1; n <= Math.Min(segments.Length, DimensionReferenceDensity.MaxDimensionsInRow); n++)
            {
                for (int start = 0; start + n <= segments.Length; start++)
                {
                    double mean = segments.Skip(start).Take(n).Average();
                    step = Math.Min(step, mean / n);
                    if (mean < n * S)
                    {
                        crowded.UnionWith(Enumerable.Range(start, n));
                    }
                }
            }

            DimensionReferenceDensity.Profile forward = ProfileOf(segments);
            DimensionReferenceDensity.Profile mirror = ProfileOf([.. Enumerable.Reverse(segments)]);
            bool same = crowded.Count == forward.CrowdedCount && forward.CrowdedCount == mirror.CrowdedCount
                && Math.Abs(step - forward.StepMm) < 1e-9 && Math.Abs(forward.StepMm - mirror.StepMm) < 1e-9;
            if (!same)
            {
                Assert.Fail(string.Join(", ", segments));
            }
        }
    }

    [Fact]
    public void CrowdedFollowsCriticalStep() =>
        Assert.Equal(0, DimensionReferenceDensity.MeasureSpacing(Faces(2000, 149, 120, 149, 2000), 40).CrowdedCount);

    [Fact]
    public void ThreeInRowGiveAverageOverThree() => Assert.Equal(400d / 9, StepOf(2000, 140, 120, 140, 2000), 9);

    [Fact]
    public void LongerRunLowersStep() => Assert.Equal(48, StepOf(9000, 240, 240, 240, 240, 240, 9000), 9);

    [Fact]
    public void RunLongerThanSevenDoesNotCount() => Assert.Equal(240d / 7, StepOf(240, 240, 240, 240, 240, 240, 240, 240), 9);

    [Fact]
    public void SingleShortSegmentIsRun() => Assert.Equal(40, StepOf(2000, 40, 2000), 9);

    [Fact]
    public void TwoInRowGiveAverageOverTwo()
    {
        Assert.Equal(45, StepOf(2000, 90, 90, 2000), 9);
        Assert.Equal(45, StepOf(2000, 60, 120, 2000), 9);
    }

    [Fact]
    public void SparseLineGivesLargeStep() => Assert.Equal(6500d / 9, StepOf(2000, 1500, 3000), 9);

    [Fact]
    public void SegmentsRoundToWholeMm() => Assert.Equal(50, StepOf(150.4, 150, 149.6), 9);

    [Fact]
    public void OrderOfFacesDoesNotMatter() =>
        Assert.Equal(
            DimensionReferenceDensity.CalculateSpacingMm([0, 5000, 5100, 5200, 5300, 10000]),
            DimensionReferenceDensity.CalculateSpacingMm([5200, 10000, 0, 5300, 5100, 5000]));

    [Fact]
    public void CoincidentFacesAreZeroSegments()
    {
        Assert.Equal(0, DimensionReferenceDensity.CalculateSpacingMm([0, 0, 0, 0]));
        Assert.Equal(3, CrowdedAt([0, 0, 0, 0]));
    }

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 1500d })]
    public void FewerThanTwoFacesGiveInfinity(double[] along)
    {
        DimensionReferenceDensity.Profile profile = DimensionReferenceDensity.MeasureSpacing(along, S);
        Assert.True(double.IsPositiveInfinity(profile.StepMm));
        Assert.Equal(0, profile.CrowdedCount);
    }

    [Fact]
    public void FormatMmIsWholeMmOrInfinity()
    {
        Assert.Equal("47", DimensionReferenceDensity.FormatMm(140d / 3));
        Assert.Equal("∞", DimensionReferenceDensity.FormatMm(double.PositiveInfinity));
    }

    [Fact]
    public void QueuePutsLargerAreaThenLessDenseFirst()
    {
        DimLine dense = Queued(1, 10, 500);
        DimLine small = Queued(2, 100, 10);
        DimLine none = Queued(3, 100);
        DimLine large = Queued(4, 100, 400);
        DimLine mixed = Queued(5, 100, 500, 5);
        DimLine noneLater = Queued(6, 100);
        DimLine largeDense = Queued(7, 10, 400);

        int[] order = [.. RoomLineMerger.OrderMergeCandidates([dense, small, none, large, mixed, noneLater, largeDense]).Select(static line => line.TraceId)];

        Assert.Equal([1, 4, 7, 5, 2, 3, 6], order);
    }

    private static DimLine Queued(int trace, double stepMm, params double[] isoFtSq)
    {
        RoomRef[] rooms = [.. isoFtSq.Select((area, i) => new RoomRef(new ElementId(i + 1), area, XYZ.Zero))];
        return new DimLine(XYZ.BasisX, XYZ.BasisY, 0, 1, 0, rooms)
        {
            TraceId = trace,
            Score = new DimLineScore(0, 0, 0, stepMm),
        };
    }
}
