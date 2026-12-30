using AutoDimensionModule.Settings;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class ThresholdRowTests
{
    [Fact]
    public void ParameterHintsStayShortEnoughForTheSettingsPanel()
    {
        foreach (ThresholdInfo info in DimensionSettingsCatalog.Items)
        {
            double standard = DimensionAlgorithmSettings.GetDefaultValue(info.Name);
            var row = new ThresholdRow(info, standard);
            int length = row.Hint.Length;

            Assert.InRange(length, 1, 120);
        }
    }
}
