using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionVisibilityTests
{
    [Fact]
    public void EnablingDebugDoesNotShowLayerAndDisablingClearsIt()
    {
        var visibility = new DimensionVisibility(DimStep.Contour);

        visibility = visibility.WithShown(true);
        Assert.False(visibility.Shown);
        visibility = visibility.WithDebug(true);
        Assert.True(visibility.CanShow);
        Assert.False(visibility.Shown);
        visibility = visibility.WithShown(true);
        Assert.True(visibility.Shown);
        visibility = visibility.WithDebug(false);
        Assert.False(visibility.CanShow);
        Assert.False(visibility.Shown);
        Assert.False(visibility.WithDebug(true).Shown);
    }

    [Fact]
    public void JournalOnlyStageNeverShowsItsLayer()
    {
        var visibility = new DimensionVisibility(DimStep.Faces, true, true);

        Assert.False(visibility.CanShow);
        Assert.False(visibility.Shown);
    }

    [Fact]
    public void OnlyOptionalPlanStagesCanBeToggledIndividually()
    {
        foreach (DimStep step in Enum.GetValues<DimStep>())
        {
            var row = new StepRow(step, string.Empty);
            Assert.Equal(step is DimStep.CrossMerge or DimStep.Extend or DimStep.DupRef or DimStep.Dimensions or DimStep.SharedMerge or DimStep.Planning, row.CanToggleExecution);
        }
    }

    [Fact]
    public void SettingsNormalizationMatchesRowTransitionsOnLoadAndSave()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "settings.xml");
        foreach (DimStep step in Enum.GetValues<DimStep>())
        {
            DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
            var row = new StepRow(step, string.Empty) { DebugEnabled = true, Shown = true };
            settings.DebugEnabled[step] = true;
            settings.Shown[step] = true;
            Assert.True(settings.TrySave(path));
            DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
            Assert.Equal(!DimensionSettingsCatalog.GetStage(step).JournalOnly && loaded.IsEnabled(step), loaded.Shown[step]);
            Assert.Equal(row.Shown, loaded.Shown[step]);

            settings.DebugEnabled[step] = false;
            Assert.True(settings.TrySave(path));
            loaded = DimensionAlgorithmSettings.Load(path);
            Assert.All(loaded.Shown.Values, Assert.False);
        }
    }
}
