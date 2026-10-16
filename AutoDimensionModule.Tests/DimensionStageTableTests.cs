using AutoDimensionModule.Core;
using Xunit;

namespace AutoDimensionModule.Tests;

public class DimensionStageTableTests
{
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

    // Номер — имя слоя в сохранённых моделях: 15 удалён и не переиспользуется.
    [Fact]
    public void StepNumbersSkipRetiredFifteen()
    {
        DimStep[] steps = [.. Enum.GetValues(typeof(DimStep)).Cast<DimStep>()];
        int[] expected = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 16];

        Assert.Equal(expected, steps.Select(static step => (int)step));
    }

    // Порядок по умолчанию: файл без <Steps> берёт его, перестановка строк таблицы меняет прогон у всех.
    [Fact]
    public void GroupsKeepDefaultOrder()
    {
        Assert.Equal([DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom], DimensionSettingsCatalog.RoomSteps);
        Assert.Equal([DimStep.Faces], DimensionSettingsCatalog.PreparationSteps);
        Assert.Equal([DimStep.CrossMerge], DimensionSettingsCatalog.PlanSteps);
        Assert.Equal(3, (int)DimStep.Faces);
        Assert.Equal(4, (int)DimStep.Finish);
        Assert.True(DimensionSettingsCatalog.IsJournalOnly(DimStep.Faces));
        Assert.False(DimensionSettingsCatalog.IsMovable(DimStep.DupRef));
    }
}
