using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionStepRowTests
{
    /// <summary>CrossMerge, DupRef и Planning заблокированы: всегда включены, отладка и показ не сбрасываются.</summary>
    [Theory]
    [InlineData("CrossMerge")]
    [InlineData("DupRef")]
    [InlineData("Planning")]
    public void LockedStageKeepsDebugAndVisibility(string name)
    {
        var row = new StepRow(Enum.Parse<DimStep>(name), string.Empty) { DebugEnabled = true, Shown = true };

        Assert.True(row.DebugEnabled);
        Assert.True(row.Shown);
    }

    [Fact]
    public void UiNumbersFollowExecutionOrderAndKeepStepKeys()
    {
        DimStep[] steps = [DimStep.DupRef, DimStep.Dimensions, Enum.Parse<DimStep>("Planning"), DimStep.Creation, DimStep.Text];
        Assert.Equal(new[] { "12", "13", "14", "15", "16" }, steps.Select(static step => new StepRow(step, string.Empty).Order));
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
    public void GroupVisibilityUpdatesOnlyAvailableStagesInSelectedSection()
    {
        var first = new StepRow(DimStep.Contour, "perimeter") { DebugEnabled = true };
        var second = new StepRow(DimStep.Perim, "perimeter") { DebugEnabled = true };
        var disabled = new StepRow(DimStep.Finish, "perimeter");
        var other = new StepRow(DimStep.Finish, "room") { DebugEnabled = true };
        StepRow[] rows = [first, second, disabled, other];

        Assert.False(StepRow.GroupVisibility(rows, "perimeter"));
        first.Shown = true;
        Assert.Null(StepRow.GroupVisibility(rows, "perimeter"));
        StepRow.SetGroupVisibility(rows, "perimeter", true);
        Assert.True(StepRow.GroupVisibility(rows, "perimeter"));
        Assert.False(disabled.Shown);
        Assert.False(other.Shown);
        StepRow.SetGroupVisibility(rows, "perimeter", false);
        Assert.False(StepRow.GroupVisibility(rows, "perimeter"));
    }
    [Fact]
    public void DimensionsGroupShowsOnlyAvailableDimensionsStages()
    {
        var creation = new StepRow(DimStep.Creation, "dimensions") { DebugEnabled = true };
        var text = new StepRow(DimStep.Text, "dimensions") { DebugEnabled = true };
        var plan = new StepRow(DimStep.Dimensions, "plan") { DebugEnabled = true };
        StepRow[] rows = [creation, text, plan];

        StepRow.SetGroupVisibility(rows, "dimensions", true);
        Assert.True(StepRow.GroupVisibility(rows, "dimensions"));
        Assert.True(text.Shown);
        Assert.False(creation.Shown);
        Assert.False(plan.Shown);
        StepRow.SetGroupVisibility(rows, "dimensions", false);
        Assert.False(text.Shown);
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
