using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionStageTableTests
{
    [Fact]
    public void DisplayOrderHasSeparateCornerStageAndContiguousNumbers()
    {
        StageInfo[] ordered = [.. DimensionSettingsCatalog.Stages.OrderBy(static stage => DimensionSettingsCatalog.Number(stage.Step))];
        string[] expected = ["Contour", "Perim", "Faces", "Finish", "CornerJoin", "Weight", "Offset", "RoomMerge", "Extend", "SmallRoom", "CrossMerge", "DupRef", "Dimensions", "Text", "Analysis"];

        Assert.Equal(expected, ordered.Select(static stage => stage.Step.ToString()));
        Assert.Equal(Enumerable.Range(1, 15).Select(static number => number.ToString("00")), ordered.Select(static stage => DimensionSettingsCatalog.Number(stage.Step)));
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

    // Новый или перенумерованный этап без строки в таблице падает здесь, а не подписью step.ToString() в Settings.
    [Fact]
    public void StagesCoverEveryStepInEnumOrder()
    {
        DimStep[] steps = [.. Enum.GetValues(typeof(DimStep)).Cast<DimStep>()];

        Assert.Equal(steps, DimensionSettingsCatalog.Stages.Select(static stage => stage.Step));
        Assert.All(DimensionSettingsCatalog.Stages, static stage => Assert.False(string.IsNullOrWhiteSpace(stage.Title)));
        Assert.All(DimensionSettingsCatalog.Stages, static stage => Assert.False(string.IsNullOrWhiteSpace(stage.Description)));
        Assert.Equal(steps.Length, DimensionSettingsCatalog.Stages.Select(static stage => stage.Title).Distinct().Count());
    }

    // Значение DimStep — ключ в сохранённых настройках: 15 и 16 удалены и не переиспользуются.
    [Fact]
    public void StepKeysSkipRetiredFifteenAndSixteen()
    {
        DimStep[] steps = [.. Enum.GetValues(typeof(DimStep)).Cast<DimStep>()];
        int[] expected = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 17];

        Assert.Equal(expected, steps.Select(static step => (int)step));
    }

    // Порядок по умолчанию: файл без <Steps> берёт его, перестановка строк таблицы меняет прогон у всех.
    [Fact]
    public void GroupsKeepDefaultOrder()
    {
        Assert.Equal([DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom], DimensionSettingsCatalog.RoomSteps);
        Assert.Equal([DimStep.Faces], DimensionSettingsCatalog.PreparationSteps);
        Assert.Equal([DimStep.CrossMerge], DimensionSettingsCatalog.PlanSteps);
        Assert.Equal(3, (int)DimStep.Faces);
        Assert.Equal(4, (int)DimStep.Finish);
        Assert.True(DimensionSettingsCatalog.IsJournalOnly(DimStep.Faces));
        Assert.False(DimensionSettingsCatalog.IsMovable(DimStep.DupRef));
    }
}
