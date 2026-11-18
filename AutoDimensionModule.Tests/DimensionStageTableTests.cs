using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionStageTableTests
{
    [Fact]
    public void PlacementStageIsFixedOptionalAndOwnsItsParameters()
    {
        DimStep step = Enum.Parse<DimStep>("Planning");
        Assert.Equal("15", DimensionSettingsCatalog.GetStageNumber(step));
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
        string[] expected = ["Contour", "Perim", "Faces", "Finish", "CornerJoin", "Weight", "Offset", "RoomMerge", "SmallRoom", "DupRef", "Extend", "CrossMerge", "Dimensions", "SharedMerge", "Planning", "Creation"];

        Assert.Equal(expected, ordered.Select(static stage => stage.Step.ToString()));
        Assert.Equal(Enumerable.Range(1, 16).Select(static number => number.ToString("00")), ordered.Select(static stage => DimensionSettingsCatalog.GetStageNumber(stage.Step)));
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
        Assert.Equal("16", DimensionSettingsCatalog.GetStageNumber(step));
        Assert.Equal("Создание размеров и раскладка текста", DimensionSettingsCatalog.GetStage(step).Title);
        Assert.False(DimensionSettingsCatalog.GetStage(step).JournalOnly);
        Assert.True(DimensionAlgorithmSettings.CreateDefault().IsEnabled(step));
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(info => info.Name == nameof(DimensionThresholds.DimensionLineOverhangMm));
        Assert.Equal([step], info.Steps);
        Assert.Equal([step], DimensionSettingsCatalog.Items.Single(info => info.Name == nameof(DimensionThresholds.TextLineMinNeighborLengthMm)).Steps);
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
        int[] expected = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 17, 18, 19, 20];

        Assert.Equal(expected, steps.Select(static step => (int)step));
    }

    [Fact]
    public void GroupsKeepDefaultOrder()
    {
        Assert.Equal([DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.SmallRoom], DimensionSettingsCatalog.RoomSteps);
        Assert.Equal([DimStep.Faces], DimensionSettingsCatalog.PreparationSteps);
        Assert.Equal([DimStep.Extend, DimStep.CrossMerge], DimensionSettingsCatalog.PlanSteps);
        Assert.Equal(3, (int)DimStep.Faces);
        Assert.Equal(4, (int)DimStep.Finish);
        Assert.True(DimensionSettingsCatalog.GetStage(DimStep.Faces).JournalOnly);
    }

    [Fact]
    public void LayerNamesArePersistedLineStylesAndStayFrozen()
    {
        string[] expected =
        [
            "01 DIM Contour", "02 DIM Perim", "03 DIM Faces", "04 DIM Finish", "05 DIM CornerJoin", "06 DIM Weight", "07 DIM Offset", "08 DIM RoomMerge",
            "09 DIM SmallRoom", "10 DIM LineSelection", "11 DIM Extend", "12 DIM CrossMerge", "13 DIM References", "14 DIM SharedMerge", "15 DIM Placement", "16 DIM Text",
        ];

        Assert.Equal(expected, DimensionSettingsCatalog.OrderedStages.Select(static stage => stage.LayerName));
    }

    [Fact]
    public void LogTitlesStayFrozen()
    {
        string[] expected =
        [
            "contour", "perimeter", "faces", "room bounds", "corner join", "weight filter", "room offset", "room merge",
            "small room", "duplicates", "end extend", "cross merge", "dimensions", "shared merge", "placement", "create dimensions",
        ];

        Assert.Equal(expected, DimensionSettingsCatalog.OrderedStages.Select(static stage => stage.LogTitle));
    }

    [Fact]
    public void EveryStageLayerStartsWithItsDisplayNumberAndNamesAreUnique()
    {
        StageInfo[] stages = DimensionSettingsCatalog.OrderedStages;

        Assert.All(stages, static stage => Assert.StartsWith(DimensionSettingsCatalog.GetStageNumber(stage.Step) + " DIM ", stage.LayerName, StringComparison.Ordinal));
        Assert.Equal(stages.Length, stages.Select(static stage => stage.LayerName).Distinct().Count());
        Assert.Equal(stages.Length, stages.Select(static stage => stage.LogTitle).Distinct().Count());
        Assert.Equal(stages.Length, stages.Select(static stage => stage.Number).Distinct().Count());
    }

    [Fact]
    public void SectionsAreContiguousInDisplayOrder()
    {
        StageSection[] sections = [.. DimensionSettingsCatalog.OrderedStages.Select(static stage => stage.Section)];

        Assert.Equal(sections.Order(), sections);
        Assert.Equal(4, sections.Distinct().Count());
    }

    [Fact]
    public void SharedMergeStageIsFixedOptionalAndProcessing()
    {
        DimStep step = DimStep.SharedMerge;
        Assert.Equal("14", DimensionSettingsCatalog.GetStageNumber(step));
        Assert.Equal("Склейка по общим граням", DimensionSettingsCatalog.GetStage(step).Title);
        Assert.True(DimensionSettingsCatalog.GetStage(step).Optional);
        Assert.False(DimensionSettingsCatalog.GetStage(step).JournalOnly);
        Assert.Equal(StageSection.Processing, DimensionSettingsCatalog.GetStage(step).Section);
        Assert.Equal(StageGroup.Fixed, DimensionSettingsCatalog.GetStage(step).Group);
        Assert.True(DimensionAlgorithmSettings.CreateDefault().IsEnabled(step));
    }

    [Fact]
    public void OnlySixProcessingStagesCanBeSwitchedOff()
    {
        DimStep[] optional = [.. DimensionSettingsCatalog.OrderedStages.Where(static stage => stage.Optional).Select(static stage => stage.Step)];

        Assert.Equal([DimStep.DupRef, DimStep.Extend, DimStep.CrossMerge, DimStep.Dimensions, DimStep.SharedMerge, DimStep.Planning], optional);
        Assert.All(optional, static step => Assert.Equal(StageSection.Processing, DimensionSettingsCatalog.GetStage(step).Section));
    }

    [Fact]
    public void SectionDecidesWhichGroupSwitchGovernsAStage()
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.PerimeterEnabled = false;
        settings.RoomsEnabled = false;
        settings.DimensionsEnabled = false;

        Assert.All(DimensionSettingsCatalog.OrderedStages, stage => Assert.Equal(stage.Section == StageSection.Processing, settings.IsGroupEnabled(stage.Step)));
    }
}
