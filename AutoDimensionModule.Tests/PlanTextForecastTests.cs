using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using AutoDimensionModule.Services.TextLayout;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanTextForecastTests
{
    private static readonly LabelMetrics Glyph = LabelLayoutConfig.CreateMetrics(1, 1, typeOffset: 0.5);

    private static ChainFact Vertical(params double[] alongMm) => new(
        1, false, 0, 1, 1000,
        [.. alongMm.Select(static along => new WitnessFact(along, 0, 0, 1, WitnessHost.Crossing))],
        [], int.MaxValue, string.Empty, 0, TraceId: 7);

    private static LayoutLabel Fact(PlanTextForecast.Label label, double shiftFt = 0) => new(
        0, 0, 0, 1, label.Origin, label.DefaultPosition + new LabelPoint(-1, 0) * shiftFt, new LabelPoint(0, 1), new LabelPoint(-1, 0),
        label.Width, label.Height, CharCount: label.CharCount);

    [Fact]
    public void LabelSitsMidSegmentOffsetAlongCanonicalPerp()
    {
        List<PlanTextForecast.Label> labels = PlanTextForecast.BuildLabels(Vertical(3400, 0, 0), Glyph);

        PlanTextForecast.Label label = Assert.Single(labels);
        Assert.Equal(4, label.CharCount);
        Assert.Equal(UnitManager.MmToFoot(1700), label.Origin.Y, 9);
        Assert.Equal(-UnitManager.MmToFoot(1000), label.Origin.X, 9);
        Assert.Equal(label.Origin.X - 0.5, label.DefaultPosition.X, 9);
        Assert.Equal(Glyph.WithVisibleTextWidth(new VisibleText(4, false)).Width, label.Width, 9);
    }

    [Fact]
    public void CalibrationCountsToleranceBiasAndCountMismatch()
    {
        List<PlanTextForecast.Label> labels = PlanTextForecast.BuildLabels(Vertical(0, 1000, 2500), Glyph);
        var calibration = new PlanTextForecast.Calibration();

        calibration.RecordChainComparison(7, labels, [Fact(labels[0]), Fact(labels[1], shiftFt: Glyph.Height)]);
        calibration.RecordChainComparison(8, labels, [Fact(labels[0])]);

        Assert.Equal(2, calibration.Chains);
        Assert.Equal(1, calibration.CountMismatches);
        Assert.Equal(2, calibration.Compared);
        Assert.Equal(1, calibration.Matched);
        Assert.Equal(UnitManager.FootToMm(Glyph.Height) / 2, calibration.BiasNormalMm, 6);
        Assert.Equal(0, calibration.BiasAlongMm, 6);
        Assert.Contains("#7[1]", calibration.DescribeResults());
        Assert.Contains("#8 подписей 2→1", calibration.DescribeResults());
    }
}
