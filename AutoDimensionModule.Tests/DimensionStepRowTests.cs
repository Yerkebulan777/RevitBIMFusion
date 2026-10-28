using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionStepRowTests
{
    [Theory]
    [InlineData(DimStep.CrossMerge)]
    [InlineData(DimStep.DupRef)]
    [InlineData(DimStep.Analysis)]
    internal void DisablingStageClearsDebugAndVisibility(DimStep step)
    {
        var row = new StepRow(step, string.Empty) { DebugEnabled = true, Shown = true };
        var notifications = new List<string?>();
        row.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

        Assert.True(row.CanToggle);
        row.Enabled = false;
        Assert.False(row.Enabled);
        Assert.False(row.DebugEnabled);
        Assert.False(row.CanShow);
        Assert.False(row.Shown);
        Assert.Contains(nameof(StepRow.DebugEnabled), notifications);
        Assert.Contains(nameof(StepRow.CanShow), notifications);
        Assert.Contains(nameof(StepRow.Shown), notifications);

        row.DebugEnabled = true;
        row.Shown = true;
        Assert.False(row.DebugEnabled);
        Assert.False(row.Shown);
        row.Enabled = true;
        Assert.False(row.DebugEnabled);
        Assert.False(row.Shown);
    }

    [Fact]
    public void PlacementStageUsesStandardTogglesAndRestoresEnabledDefault()
    {
        DimStep step = Enum.Parse<DimStep>("Planning");
        var row = new StepRow(step, string.Empty) { DebugEnabled = true, Shown = true };
        Assert.True(row.CanToggle);
        Assert.True(row.CanShow);
        Assert.True(row.Shown);
        row.Enabled = false;
        Assert.False(row.DebugEnabled);
        Assert.False(row.Shown);
        row.Enabled = true;
        StepRow.RestoreDefaultOrder(new List<StepRow> { row });
        Assert.True(row.Enabled);
    }

    [Fact]
    public void UiNumbersFollowExecutionOrderAndKeepStepKeys()
    {
        DimStep[] steps = [DimStep.DupRef, DimStep.Dimensions, Enum.Parse<DimStep>("Planning"), DimStep.Creation, DimStep.Text, DimStep.Analysis];
        Assert.Equal(new[] { "12", "13", "14", "15", "16", "17" }, steps.Select(static step => new StepRow(step, string.Empty).Order));
        Assert.Equal(12, (int)DimStep.Dimensions);
    }

    [Fact]
    public void RoomStepsStayEnabledAndLockedInSettings()
    {
        foreach (DimStep step in DimensionSettingsCatalog.PreparationSteps.Concat(DimensionSettingsCatalog.RoomSteps))
        {
            var row = new StepRow(step, string.Empty) { Enabled = false };

            Assert.False(row.CanToggle);
            Assert.True(row.Enabled);
        }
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
    public void DuplicateStageExplainsFullyDuplicatedLinesAndAllowsVisibilityWithDebug()
    {
        var row = new StepRow(DimStep.DupRef, string.Empty);

        Assert.False(row.CanShow);
        row.DebugEnabled = true;
        Assert.True(row.CanShow);
        Assert.False(row.Shown);
        row.Shown = true;
        Assert.True(row.Shown);
        Assert.Contains("все размерные грани", row.DebugTip);
        Assert.Contains("все размерные грани", row.ShownTip);
        Assert.Contains("причины удаления", row.DebugTip);
        Assert.Contains("при точном равенстве — обе", row.Description);
        Assert.Contains("Отбор работает без отладки", row.Description);
        row.DebugEnabled = false;
        Assert.False(row.Shown);
        Assert.False(row.CanShow);
    }

}
