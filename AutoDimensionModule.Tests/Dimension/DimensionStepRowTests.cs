using AutoDimensionModule.Settings;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionStepRowTests
{
    /// <summary>Переключатель выполнения не сбрасывает отладку и показ в строке.</summary>
    [Theory]
    [InlineData("CrossMerge")]
    [InlineData("SmallRoom")]
    [InlineData("Dimensions")]
    [InlineData("Planning")]
    public void LockedStageKeepsDebugAndVisibility(string name)
    {
        var row = new StepRow(Enum.Parse<DimStep>(name), string.Empty) { DebugEnabled = true, Shown = true };

        Assert.True(row.DebugEnabled);
        Assert.True(row.Shown);
    }

    [Fact]
    public void DimensionsStageCanToggleExecutionInUi()
    {
        var row = new StepRow(DimStep.Dimensions, string.Empty);
        Assert.True(row.CanToggleExecution);
        Assert.Equal("Выполнять этап", row.ExecutionTip);
        Assert.Equal("Показывать оставшиеся линии после отбора граней и склейки", row.ShownTip);
    }

    [Fact]
    public void UiNumbersFollowExecutionOrderAndKeepStepKeys()
    {
        DimStep[] steps = [DimStep.Extend, DimStep.SmallRoom, DimStep.Dimensions, DimStep.Planning, DimStep.Creation];
        Assert.Equal(new[] { "05", "06", "08", "09", "10" }, steps.Select(static step => new StepRow(step, string.Empty).Order));
        Assert.Equal(12, (int)DimStep.Dimensions);
    }

    [Fact]
    public void SnapshotVisibilityRequiresDebugAndClearsWhenDebugIsDisabled()
    {
        foreach (DimStep step in Enum.GetValues<DimStep>())
        {
            var row = new StepRow(step, string.Empty);
            var notifications = new List<string?>();
            row.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

            Assert.False(row.CanShow);
            row.Shown = true;
            Assert.False(row.Shown);

            row.DebugEnabled = true;
            Assert.Equal(!DimensionSettingsCatalog.GetStage(step).JournalOnly, row.CanShow);
            Assert.False(row.Shown);
            row.Shown = true;
            Assert.Equal(!DimensionSettingsCatalog.GetStage(step).JournalOnly, row.Shown);

            notifications.Clear();
            row.DebugEnabled = false;
            Assert.False(row.Shown);
            Assert.False(row.CanShow);
            Assert.Contains(nameof(StepRow.Shown), notifications);
            Assert.Contains(nameof(StepRow.CanShow), notifications);
            Assert.Contains(nameof(StepRow.DebugEnabled), notifications);

            row.DebugEnabled = true;
            Assert.False(row.Shown);
        }
    }

    [Fact]
    public void CombinedStageExplainsFilteringAndAllowsVisibilityWithDebug()
    {
        var row = new StepRow(DimStep.SmallRoom, string.Empty);

        Assert.False(row.CanShow);
        row.DebugEnabled = true;
        Assert.True(row.CanShow);
        Assert.False(row.Shown);
        row.Shown = true;
        Assert.True(row.Shown);
        Assert.Contains("перенос привязок", row.DebugTip);
        Assert.Contains("оставшиеся линии", row.ShownTip);
        Assert.Contains("причины удаления", row.DebugTip);
        Assert.Contains("При равном приоритете обе линии остаются", row.Description);
        Assert.Contains("Удаление повторов работает при выключенной отладке", row.Description);
        row.DebugEnabled = false;
        Assert.False(row.Shown);
        Assert.False(row.CanShow);
    }

}
