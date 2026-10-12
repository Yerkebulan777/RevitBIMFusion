using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionStepRowTests
{
    [Fact]
    public void SnapshotVisibilityRequiresDebugAndClearsWhenDebugIsDisabled()
    {
        foreach (DimStep step in Enum.GetValues<DimStep>().Where(static step => step < DimStep.Dimensions && step != DimStep.Faces))
        {
            var row = new StepRow(step, string.Empty);
            var notifications = new List<string?>();
            row.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);

            Assert.False(row.CanShow);
            row.Shown = true;
            Assert.False(row.Shown);

            row.DebugEnabled = true;
            Assert.True(row.CanShow);
            Assert.False(row.Shown);
            row.Shown = true;
            Assert.True(row.Shown);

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

    [Theory]
    [InlineData((int)DimStep.Faces)]
    public void JournalOnlyStageKeepsDebugButNeverAllowsVisibility(int stageNumber)
    {
        var row = new StepRow((DimStep)stageNumber, string.Empty);

        Assert.True(row.HasLayer);
        Assert.False(row.CanShow);
        row.DebugEnabled = true;
        row.Shown = true;

        Assert.True(row.DebugEnabled);
        Assert.False(row.CanShow);
        Assert.False(row.Shown);
        Assert.Contains("подробный лог", row.DebugTip);
        Assert.Contains("не рисуются", row.DebugTip);
        Assert.Contains("Недоступно", row.ShownTip);

        row.DebugEnabled = false;
        Assert.False(row.CanShow);
        Assert.False(row.Shown);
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
        Assert.Contains("при равенстве остаются обе", row.Description);
        Assert.Contains("Удаление не зависит от отладки", row.Description);
        row.DebugEnabled = false;
        Assert.False(row.Shown);
        Assert.False(row.CanShow);
    }

    [Fact]
    public void DimensionsAndTextVisibilityRemainIndependentFromDebug()
    {
        foreach (DimStep step in new[] { DimStep.Dimensions, DimStep.Text })
        {
            var row = new StepRow(step, string.Empty) { Shown = true };

            Assert.True(row.CanShow);
            Assert.True(row.Shown);
            row.DebugEnabled = true;
            row.DebugEnabled = false;
            Assert.True(row.Shown);
            Assert.True(row.CanShow);
        }
    }

    [Fact]
    public void AnalysisHasNoVisibilityControl()
    {
        var row = new StepRow(DimStep.Analysis, string.Empty) { Shown = true };

        Assert.False(row.HasLayer);
        Assert.False(row.CanShow);
        Assert.False(row.Shown);
        Assert.True(row.CanToggle);
    }
}
