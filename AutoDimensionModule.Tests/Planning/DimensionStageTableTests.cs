using AutoDimensionModule.Settings;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionStageTableTests
{
    [Theory]
    [InlineData("04 DIM Finish", "04")]
    [InlineData("05 DIM CornerJoin", "04")]
    [InlineData("06 DIM Weight", "04")]
    [InlineData("07 DIM Offset", "04")]
    [InlineData("08 DIM RoomMerge", "04")]
    [InlineData("05 DIM LineSelection", "06")]
    [InlineData("06 DIM Extend", "05")]
    [InlineData("09 DIM LineSelection", "06")]
    [InlineData("10 DIM Extend", "05")]
    [InlineData("11 DIM CrossMerge", "07")]
    [InlineData("12 DIM References", "08")]
    [InlineData("13 DIM Placement", "09")]
    [InlineData("14 DIM Text", "10")]
    [InlineData("14 DIM Creation", "10")]
    [InlineData("09 DIM SmallRoom", "06")]
    [InlineData("10 DIM LineSelection", "06")]
    [InlineData("11 DIM Extend", "05")]
    [InlineData("12 DIM CrossMerge", "07")]
    [InlineData("13 DIM References", "08")]
    [InlineData("14 DIM Placement", "09")]
    [InlineData("15 DIM Creation", "10")]
    [InlineData("15 DIM Text", "10")]
    public void RenumberedLayerUsesItsCurrentStageVisibility(string name, string number)
    {
        var layer = Assert.Single(DimLineStyles.RenumberedLayers, layer => layer.Name == name);
        Assert.Equal(number, DimensionSettingsCatalog.GetStageNumber(layer.Step));
    }

    [Fact]
    public void CurrentLayerNamesAreNotListedAsFormer()
        => Assert.Empty(DimensionSettingsCatalog.Stages.Select(static stage => stage.LayerName)
            .Intersect(DimLineStyles.RenumberedLayers.Select(static layer => layer.Name)));

    [Fact]
    public void ThresholdStepsDoNotRepeat()
        => Assert.All(DimensionSettingsCatalog.Items, static info => Assert.Equal(info.Steps.Distinct(), info.Steps));

    [Fact]
    public void PlacementStageIsFixedOptionalAndOwnsItsParameters()
    {
        DimStep step = Enum.Parse<DimStep>("Planning");
        Assert.Equal("09", DimensionSettingsCatalog.GetStageNumber(step));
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
    public void DisplayOrderIsContiguous()
    {
        StageInfo[] ordered = [.. DimensionSettingsCatalog.Stages.OrderBy(static stage => DimensionSettingsCatalog.GetStageNumber(stage.Step))];
        string[] expected = ["Contour", "Perim", "Faces", "Rooms", "Extend", "SmallRoom", "CrossMerge", "Dimensions", "Planning", "Creation"];

        Assert.Equal(expected, ordered.Select(static stage => stage.Step.ToString()));
        Assert.Equal(Enumerable.Range(1, 10).Select(static number => number.ToString("00")), ordered.Select(static stage => DimensionSettingsCatalog.GetStageNumber(stage.Step)));
    }

    [Fact]
    public void CornerThresholdsBelongOnlyToRoomStage()
    {
        string[] names = [nameof(DimensionThresholds.RoomCornerStitchMinDeg), nameof(DimensionThresholds.RoomCornerStitchMaxDeg), nameof(DimensionThresholds.RoomCornerStitchMaxGapMm)];
        foreach (string name in names)
        {
            ThresholdInfo info = DimensionSettingsCatalog.Items.Single(info => info.Name == name);
            Assert.Equal(["Rooms"], info.Steps.Select(static step => step.ToString()));
        }
    }

    [Fact]
    public void CreationStageIncludesTextLayoutAndOwnsParameters()
    {
        DimStep step = DimStep.Creation;
        Assert.Equal("10", DimensionSettingsCatalog.GetStageNumber(step));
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
    public void StepKeysDoNotReuseRetiredValues()
    {
        DimStep[] steps = [.. Enum.GetValues(typeof(DimStep)).Cast<DimStep>()];
        int[] expected = [1, 2, 3, 4, 8, 9, 10, 12, 18, 19];

        Assert.Equal(expected, steps.Select(static step => (int)step));
    }

    [Fact]
    public void GroupsKeepDefaultOrder()
    {
        Assert.Equal([DimStep.Extend, DimStep.CrossMerge], DimensionSettingsCatalog.PlanSteps);
        Assert.Equal(3, (int)DimStep.Faces);
        Assert.Equal(4, (int)DimStep.Rooms);
        Assert.True(DimensionSettingsCatalog.GetStage(DimStep.Faces).JournalOnly);
    }

    [Fact]
    public void LayerNamesFollowTheCombinedStageNumbering()
    {
        string[] expected =
        [
            "01 DIM Contour", "02 DIM Perim", "03 DIM Faces", "04 DIM Rooms", "05 DIM Extend",
            "06 DIM LineSelection", "07 DIM CrossMerge", "08 DIM References", "09 DIM Placement", "10 DIM Text",
        ];

        Assert.Equal(expected, DimensionSettingsCatalog.OrderedStages.Select(static stage => stage.LayerName));
    }

    [Fact]
    public void LogTitlesStayFrozen()
    {
        string[] expected =
        [
            "contour", "perimeter", "faces", "room lines", "end extend",
            "line selection", "cross merge", "dimensions", "placement", "create dimensions",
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
    public void DimensionsStageIsFixedOptionalAndProcessing()
    {
        DimStep step = DimStep.Dimensions;
        Assert.Equal("08", DimensionSettingsCatalog.GetStageNumber(step));
        Assert.Equal("Отбор граней и склейка", DimensionSettingsCatalog.GetStage(step).Title);
        Assert.True(DimensionSettingsCatalog.GetStage(step).Optional);
        Assert.False(DimensionSettingsCatalog.GetStage(step).JournalOnly);
        Assert.Equal(StageSection.Processing, DimensionSettingsCatalog.GetStage(step).Section);
        Assert.True(DimensionAlgorithmSettings.CreateDefault().IsEnabled(step));
    }

    [Fact]
    public void OnlyFiveProcessingStagesCanBeSwitchedOff()
    {
        DimStep[] optional = [.. DimensionSettingsCatalog.OrderedStages.Where(static stage => stage.Optional).Select(static stage => stage.Step)];

        Assert.Equal([DimStep.Extend, DimStep.SmallRoom, DimStep.CrossMerge, DimStep.Dimensions, DimStep.Planning], optional);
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
