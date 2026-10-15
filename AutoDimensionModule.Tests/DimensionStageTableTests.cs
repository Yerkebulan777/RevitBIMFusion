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

        Assert.Equal(Enumerable.Range(1, 15), steps.Select(static step => (int)step));
        Assert.Equal(steps, DimensionSettingsCatalog.Stages.Select(static stage => stage.Step));
        Assert.All(DimensionSettingsCatalog.Stages, static stage => Assert.False(string.IsNullOrWhiteSpace(stage.Title)));
        Assert.All(DimensionSettingsCatalog.Stages, static stage => Assert.False(string.IsNullOrWhiteSpace(stage.Description)));
        Assert.Equal(steps.Length, DimensionSettingsCatalog.Stages.Select(static stage => stage.Title).Distinct().Count());
    }

    // Порядок по умолчанию: файл без <Steps> берёт его, перестановка строк таблицы меняет прогон у всех.
    [Fact]
    public void GroupsKeepDefaultOrder()
    {
        Assert.Equal([DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom], DimensionSettingsCatalog.RoomSteps);
        Assert.Equal([DimStep.Faces], DimensionSettingsCatalog.PreparationSteps);
        Assert.Equal([DimStep.CrossMerge, DimStep.ExtendAfterMerge], DimensionSettingsCatalog.PlanSteps);
        Assert.Equal(3, (int)DimStep.Faces);
        Assert.Equal(4, (int)DimStep.Finish);
        Assert.True(DimensionSettingsCatalog.IsJournalOnly(DimStep.Faces));
        Assert.False(DimensionSettingsCatalog.IsMovable(DimStep.DupRef));
    }
}
