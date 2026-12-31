using AutoDimensionModule.Settings;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class ThresholdSliderTests
{
    [Fact]
    public void EveryThresholdHasFiveDistinctValidPresetsWithDefaultInCenter()
    {
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            double standard = DimensionAlgorithmSettings.GetDefaultValue(info.Name);
            var row = new ThresholdRow(info, standard);

            Assert.Equal(5, row.SliderValues.Count);
            int defaultIndex = standard <= info.Min ? 0 : 2;
            Assert.Equal(standard, row.SliderValues[defaultIndex]);
            Assert.Equal(defaultIndex, row.SliderPosition);
            double step = row.SliderValues[1] - row.SliderValues[0];
            for (int i = 0; i < row.SliderValues.Count; i++)
            {
                double current = row.SliderValues[i];
                bool valid = info.IsValidValue(current);
                Assert.True(valid, info.Name);
                if (i == 0)
                {
                    continue;
                }
                double previous = row.SliderValues[i - 1];
                bool increasing = current > previous;
                double interval = current - previous;
                Assert.True(increasing, info.Name);
                Assert.Equal(step, interval, 8);
            }
        }
    }

    [Fact]
    public void SliderKeepsMarginFromEveryCatalogBoundary()
    {
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            double standard = DimensionAlgorithmSettings.GetDefaultValue(info.Name);
            var row = new ThresholdRow(info, standard);
            bool aboveMinimum = standard <= info.Min ? row.SliderValues[0] >= info.Min : row.SliderValues[0] > info.Min;
            bool belowMaximum = row.SliderValues[4] < info.Max;

            Assert.True(aboveMinimum, info.Name);
            Assert.True(belowMaximum, info.Name);
        }
    }

    [Theory]
    [InlineData(nameof(DimensionThresholds.PerimeterGridMarginMm), new double[] { 400, 700, 1000, 1300, 1600 })]
    [InlineData(nameof(DimensionThresholds.PerimeterContourGuideMinWidthMm), new double[] { 10, 20, 30, 40, 50 })]
    [InlineData(nameof(DimensionThresholds.PerimeterFacadeMaxWythes), new double[] { 3, 4, 5, 6, 7 })]
    [InlineData(nameof(DimensionThresholds.ContourMinTurnSin), new double[] { 0.3, 0.4, 0.5, 0.6, 0.7 })]
    [InlineData(nameof(DimensionThresholds.MergeLineMinScore), new double[] { 0, 0.2, 0.4, 0.6, 0.8 })]
    [InlineData(nameof(DimensionThresholds.MergePairMinScore), new double[] { 0, 0.2, 0.4, 0.6, 0.8 })]
    [InlineData(nameof(DimensionThresholds.RoomOffsetExtraGapShare), new double[] { 0.04, 0.07, 0.1, 0.13, 0.16 })]
    [InlineData(nameof(DimensionThresholds.ReachToWallMaxMm), new double[] { 500, 1000, 1500, 2000, 2500 })]
    [InlineData(nameof(DimensionThresholds.ContourFacadeExtendMaxMm), new double[] { 3000, 4000, 5000, 6000, 7000 })]
    [InlineData(nameof(DimensionThresholds.ReachMaxMm), new double[] { 1000, 2000, 3000, 4000, 5000 })]
    public void PresetsUseRoundedValuesWithinCatalogLimits(string name, double[] expected)
    {
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(info => info.Name == name);
        var row = new ThresholdRow(info, expected[2]);

        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i], row.SliderValues[i], 8);
        }
    }

    [Fact]
    public void OpeningAndTypingDoNotSnapExactValuesToSliderPresets()
    {
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(static item => item.Name == nameof(DimensionThresholds.PerimeterGridMarginMm));
        var row = new ThresholdRow(info, 1234);
        var notifications = new List<string?>();
        row.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        Assert.Equal(1234, row.Value);
        Assert.Equal(3, row.SliderPosition);
        row.Text = "9876";
        Assert.Equal(4, row.SliderPosition);
        Assert.Equal(9876, row.Value);
        Assert.Equal("9876", row.Text);
        Assert.Contains(nameof(ThresholdRow.SliderPosition), notifications);
    }

    [Fact]
    public void SliderChangesValueRecoversInvalidInputAndResetReturnsToCenter()
    {
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(static item => item.Name == nameof(DimensionThresholds.PerimeterGridMarginMm));
        var row = new ThresholdRow(info, 1000);

        row.SliderPosition = 0;
        Assert.Equal(400, row.Value);
        Assert.Equal("400", row.Text);
        Assert.True(row.IsModified);
        row.Text = "invalid";
        Assert.False(row.IsValid);
        row.SliderPosition = 4;
        Assert.True(row.IsValid);
        Assert.Equal(1600, row.Value);
        row.RestoreDefaultValue();
        Assert.Equal(1000, row.Value);
        Assert.Equal(2, row.SliderPosition);
        Assert.False(row.IsModified);
    }
}
