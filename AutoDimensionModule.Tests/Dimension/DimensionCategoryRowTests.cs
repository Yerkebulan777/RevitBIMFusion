using AutoDimensionModule.Settings;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCategoryRowTests
{
    [Fact]
    public void RowIsNumberedAfterTheLastStageAndKeepsItsSection()
    {
        var row = new DimensionCategoryRow("РАЗМЕРЫ", true);

        Assert.Equal("11", row.Order);
        Assert.Equal(DimensionSettingsCatalog.OrderedStages[^1].Number + 1, int.Parse(row.Order));
        Assert.Equal("РАЗМЕРЫ", row.Section);
        Assert.Equal("Видимость размеров", row.Name);
        Assert.DoesNotContain(DimensionSettingsCatalog.OrderedStages, stage => stage.Title == row.Name);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckboxShowsTheStateOfTheActiveView(bool viewShown)
    {
        var row = new DimensionCategoryRow(string.Empty, viewShown);

        Assert.Equal(viewShown, row.Shown);
        Assert.False(row.CanShow);
        Assert.False(row.DebugEnabled);

        row.DebugEnabled = true;

        Assert.True(row.CanShow);
        Assert.Equal(viewShown, row.Shown);
    }

    [Fact]
    public void DebugKeepsTheChosenVisibilityState()
    {
        var row = new DimensionCategoryRow(string.Empty, true) { DebugEnabled = true, Shown = false };

        row.DebugEnabled = false;
        row.DebugEnabled = true;

        Assert.False(row.Shown);
        Assert.Contains("отладку", new DimensionCategoryRow(string.Empty, true).ShownTip);
        Assert.Contains("Показывать категорию", new DimensionCategoryRow(string.Empty, false) { DebugEnabled = true }.ShownTip);
    }

    [Fact]
    public void ExecutionReflectsTheGroupButCannotBeToggled()
    {
        var row = new DimensionCategoryRow(string.Empty, true);

        Assert.False(row.ExecutionEnabled);
        Assert.False(row.HasModified);

        row.ExecutionEnabled = true;

        Assert.True(row.ExecutionEnabled);
        Assert.False(row.HasModified);

        row.DebugEnabled = true;
        Assert.True(row.HasModified);
    }

    [Fact]
    public void CheckboxChangeIsNotified()
    {
        var row = new DimensionCategoryRow(string.Empty, true);
        var changes = new List<string?>();
        row.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        row.Shown = false;

        Assert.Equal([nameof(DimensionCategoryRow.Shown), nameof(DimensionCategoryRow.HasModified)], changes);
        Assert.False(row.Shown);
    }

    [Fact]
    public void ResetReturnsTheCheckboxToTheStateOfTheActiveView()
    {
        var shown = new DimensionCategoryRow(string.Empty, true) { DebugEnabled = true, Shown = false };
        var hidden = new DimensionCategoryRow(string.Empty, false) { DebugEnabled = true, Shown = true };

        shown.Reset();
        hidden.Reset();

        Assert.True(shown.Shown);
        Assert.False(shown.DebugEnabled);
        Assert.False(hidden.Shown);
        Assert.False(hidden.DebugEnabled);
    }

    [Fact]
    public void WithoutActiveViewTheCheckboxIsDisabledAndStaysUnchecked()
    {
        var row = new DimensionCategoryRow(string.Empty, null) { DebugEnabled = true, Shown = true };

        Assert.False(row.CanShow);
        Assert.False(row.Shown);
        Assert.Equal("Недоступно: нет активного вида", row.ShownTip);
    }
}
