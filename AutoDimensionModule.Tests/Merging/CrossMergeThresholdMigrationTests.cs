using AutoDimensionModule.Settings;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class CrossMergeThresholdMigrationTests
{
    [Theory]
    [InlineData("MergeMaxPerpMm")]
    [InlineData("BrickworkMergePerpMm")]
    public void OldThresholdIsReplacedWithoutModifyingTheSource(string name)
    {
        string path = Path.GetTempFileName();
        try
        {
            string xml = $"""
                <AutoDimensionAlgorithm>
                  <Thresholds><Threshold Name="{name}" Value="4000"/></Thresholds>
                  <HorizontalType>Custom H</HorizontalType><VerticalType>Custom V</VerticalType>
                </AutoDimensionAlgorithm>
                """;
            File.WriteAllText(path, xml);
            DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
            Assert.Equal(1500, settings.Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
            Assert.Equal("Custom H", settings.HorizontalTypeName);
            Assert.Equal(xml, File.ReadAllText(path));

            Assert.True(settings.TrySave(path));
            Assert.Contains("Name=\"MergeMaxPerpMm\" Value=\"1500\"", File.ReadAllText(path));
            settings.Values[nameof(DimensionThresholds.MergeMaxPerpMm)] = 2200;
            Assert.True(settings.TrySave(path));
            Assert.Equal(2200, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
            settings.Values[nameof(DimensionThresholds.MergeMaxPerpMm)] = 0;
            Assert.True(settings.TrySave(path));
            Assert.Equal(0, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void MissingThresholdUsesNewDefault()
    {
        Assert.Equal(1500, DimensionAlgorithmSettings.CreateDefault().Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
    }
}
