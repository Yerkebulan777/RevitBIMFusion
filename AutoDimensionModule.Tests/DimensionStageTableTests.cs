using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionStageTableTests
{
    [Fact]
    public void PlacementStageIsFixedOptionalAndOwnsItsParameters()
    {
        DimStep step = Enum.Parse<DimStep>("Planning");
        Assert.Equal("14", DimensionSettingsCatalog.GetStageNumber(step));
        Assert.Equal("Размещение размерных линий", DimensionSettingsCatalog.GetStage(step).Title);
        Assert.True(DimensionAlgorithmSettings.CreateDefault().IsEnabled(step));
        string[] names = [nameof(DimensionThresholds.PlanAxisRows), nameof(DimensionThresholds.PlanMaxChainProbes),
            nameof(DimensionThresholds.PlanMaxSimulations), nameof(DimensionThresholds.CrossesToleranceMm)];
        foreach (string name in names)
        {
            ThresholdInfo info = DimensionSettingsCatalog.Items.Single(info => info.Name == name);
            Assert.Equal([step], info.Steps);
        }
    }

    [Fact]
    public void DisplayOrderHasSeparateCornerStageAndContiguousNumbers()
    {
        StageInfo[] ordered = [.. DimensionSettingsCatalog.Stages.OrderBy(static stage => DimensionSettingsCatalog.GetStageNumber(stage.Step))];
        string[] expected = ["Contour", "Perim", "Faces", "Finish", "CornerJoin", "Weight", "Offset", "RoomMerge", "Extend", "SmallRoom", "CrossMerge", "DupRef", "Dimensions", "Planning", "Creation"];

        Assert.Equal(expected, ordered.Select(static stage => stage.Step.ToString()));
        Assert.Equal(Enumerable.Range(1, 15).Select(static number => number.ToString("00")), ordered.Select(static stage => DimensionSettingsCatalog.GetStageNumber(stage.Step)));
        Assert.Equal("CornerJoin", DimensionSettingsCatalog.RoomSteps[0].ToString());
    }

    [Fact]
    public void CornerThresholdsBelongOnlyToCornerStage()
    {
        string[] names = [nameof(DimensionThresholds.RoomCornerStitchMinDeg), nameof(DimensionThresholds.RoomCornerStitchMaxDeg), nameof(DimensionThresholds.RoomCornerStitchMaxGapMm)];
        foreach (string name in names)
        {
            ThresholdInfo info = DimensionSettingsCatalog.Items.Single(info => info.Name == name);
            Assert.Equal(["CornerJoin"], info.Steps.Select(static step => step.ToString()));
        }
    }

    [Fact]
    public void CreationStageIncludesTextLayoutAndOwnsParameters()
    {
        DimStep step = DimStep.Creation;
        Assert.Equal("15", DimensionSettingsCatalog.GetStageNumber(step));
        Assert.Equal("Создание размеров и раскладка текста", DimensionSettingsCatalog.GetStage(step).Title);
        Assert.False(DimensionSettingsCatalog.GetStage(step).JournalOnly);
        Assert.True(DimensionAlgorithmSettings.CreateDefault().IsEnabled(step));
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(info => info.Name == nameof(DimensionThresholds.DimensionLineOverhangMm));
        Assert.Equal([step], info.Steps);
        Assert.Equal([step], DimensionSettingsCatalog.Items.Single(info => info.Name == nameof(DimensionThresholds.TextLineMinNeighborLengthMm)).Steps);
        Assert.Equal([step], DimensionSettingsCatalog.Items.Single(info => info.Name == nameof(DimensionThresholds.TextStackMaxAlongShiftMm)).Steps);
    }

    [Fact]
    public void StagesCoverEveryStepInEnumOrder()
    {
        DimStep[] steps = [.. Enum.GetValues(typeof(DimStep)).Cast<DimStep>()];

        Assert.Equal(steps, DimensionSettingsCatalog.Stages.Select(static stage => stage.Step));
        Assert.All(DimensionSettingsCatalog.Stages, static stage => Assert.False(string.IsNullOrWhiteSpace(stage.Title)));
        Assert.All(DimensionSettingsCatalog.Stages, static stage => Assert.False(string.IsNullOrWhiteSpace(stage.Description)));
        Assert.Equal(steps.Length, DimensionSettingsCatalog.Stages.Select(static stage => stage.Title).Distinct().Count());
    }

    [Fact]
    public void StepKeysSkipRetiredFourteenToSixteen()
    {
        DimStep[] steps = [.. Enum.GetValues(typeof(DimStep)).Cast<DimStep>()];
        int[] expected = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 17, 18, 19];

        Assert.Equal(expected, steps.Select(static step => (int)step));
    }

    [Fact]
    public void GroupsKeepDefaultOrder()
    {
        Assert.Equal([DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom], DimensionSettingsCatalog.RoomSteps);
        Assert.Equal([DimStep.Faces], DimensionSettingsCatalog.PreparationSteps);
        Assert.Equal([DimStep.CrossMerge], DimensionSettingsCatalog.PlanSteps);
        Assert.Equal(3, (int)DimStep.Faces);
        Assert.Equal(4, (int)DimStep.Finish);
        Assert.True(DimensionSettingsCatalog.GetStage(DimStep.Faces).JournalOnly);
    }
}
