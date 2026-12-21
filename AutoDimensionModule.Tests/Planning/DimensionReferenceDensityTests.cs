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

    private static double StepOf(params double[] segmentsMm) => DimensionReferenceDensity.MeasureSpacing(Faces(segmentsMm)).StepMm;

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
        Assert.Equal((5, 520d / 5), (five.CrowdedCount, five.StepMm));
        DimensionReferenceDensity.Profile two = ProfileOf(Line(60, 130));
        Assert.Equal((2, 95d), (two.CrowdedCount, two.StepMm));
    }

    // Equality first so that two infinite steps compare equal (inf - inf is NaN).
    private static bool Close(double a, double b) => a == b || Math.Abs(a - b) < 1e-9;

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
            for (int n = 1; n <= Math.Min(segments.Length, DimensionReferenceDensity.MaxDimensionsInRow); n++)
            {
                for (int start = 0; start + n <= segments.Length; start++)
                {
                    if (segments.Skip(start).Take(n).Average() < n * S)
                    {
                        crowded.UnionWith(Enumerable.Range(start, n));
                    }
                }
            }

            // Independent oracle: enumerate every integer cutoff, including repeated transition lengths.
            double step = double.PositiveInfinity;
            if (segments.Any(x => x is >= 30 and <= 500))
            {
                step = Enumerable.Range(500, 100).Average(limit =>
                {
                    double worst = 500;
                    var row = new List<double>();
                    foreach (double segment in segments.Append(double.PositiveInfinity))
                    {
                        if (segment < 30)
                        {
                            continue;
                        }

                        if (segment <= limit)
                        {
                            row.Add(Math.Min(segment, 500));
                        }
                        else if (row.Count > 0)
                        {
                            worst = Math.Min(worst, row.Average());
                            row.Clear();
                        }
                    }

                    return worst;
                });
            }
            DimensionReferenceDensity.Profile forward = ProfileOf(segments);
            DimensionReferenceDensity.Profile mirror = ProfileOf([.. Enumerable.Reverse(segments)]);
            bool same = crowded.Count == forward.CrowdedCount && forward.CrowdedCount == mirror.CrowdedCount
                && Close(step, forward.StepMm) && Close(forward.StepMm, mirror.StepMm);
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
    public void ThreeInRowGiveAverageLength() => Assert.Equal(400d / 3, StepOf(2000, 140, 120, 140, 2000), 9);

    [Fact]
    public void RunStepIsAverageLengthNotShorterWithMoreDimensions() => Assert.Equal(240, StepOf(9000, 240, 240, 240, 240, 240, 9000), 9);

    [Fact]
    public void RunLongerThanSevenIsOneRow() => Assert.Equal(240, StepOf(240, 240, 240, 240, 240, 240, 240, 240), 9);

    [Fact]
    public void DimensionAt600BreaksTheRow() => Assert.Equal(100, StepOf(100, 100, 600, 400, 400), 9);

    [Theory]
    [InlineData(499, 299.5)]
    [InlineData(500, 300)]
    [InlineData(501, 298)]
    [InlineData(550, 200)]
    [InlineData(599, 102)]
    [InlineData(600, 100)]
    [InlineData(601, 100)]
    public void TransitionIsSmoothInBothDirections(double size, double expected)
    {
        Assert.Equal(expected, StepOf(100, size), 9);
        Assert.Equal(expected, StepOf(size, 100), 9);
    }

    [Fact]
    public void DimensionsUnder30AreIgnoredAndDoNotBreakTheRow()
    {
        Assert.Equal(100, StepOf(100, 29, 100), 9);
        Assert.Equal(100, StepOf(100, 0, 0, 100), 9);
        Assert.Equal(70, StepOf(100, 30, 29, 80), 9);
        Assert.True(double.IsPositiveInfinity(StepOf(2000, 10, 20, 2000)));
    }

    [Fact]
    public void DimensionOf30IsStillCounted() => Assert.Equal(30, StepOf(2000, 30, 2000), 9);

    [Fact]
    public void DimensionOf500IsStillShort() => Assert.Equal(500, StepOf(501, 500, 501), 9);

    [Fact]
    public void SingleShortSegmentIsRun() => Assert.Equal(40, StepOf(2000, 40, 2000), 9);

    [Fact]
    public void TwoInRowGiveAverageLength()
    {
        Assert.Equal(90, StepOf(2000, 90, 90, 2000), 9);
        Assert.Equal(90, StepOf(2000, 60, 120, 2000), 9);
    }

    [Fact]
    public void OnlyDimensionsAbove500GiveInfinity() => Assert.True(double.IsPositiveInfinity(StepOf(2000, 1500, 3000)));

    [Fact]
    public void SegmentsRoundToWholeMm() => Assert.Equal(150, StepOf(150.4, 150, 149.6), 9);

    [Fact]
    public void OrderOfFacesDoesNotMatter() =>
        Assert.Equal(
            DimensionReferenceDensity.MeasureSpacing([0, 5000, 5100, 5200, 5300, 10000]).StepMm,
            DimensionReferenceDensity.MeasureSpacing([5200, 10000, 0, 5300, 5100, 5000]).StepMm);

    [Fact]
    public void CoincidentFacesAreZeroSegments()
    {
        Assert.True(double.IsPositiveInfinity(DimensionReferenceDensity.MeasureSpacing([0, 0, 0, 0]).StepMm));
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

}
