using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionCategoryRowTests
{
    [Fact]
    public void RowIsNumberedAfterTheLastStageAndKeepsItsSection()
    {
        var row = new DimensionCategoryRow("РАЗМЕРЫ", true);

        Assert.Equal("15", row.Order);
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

        Assert.True(row.CanShow);
        Assert.Equal(viewShown, row.Shown);
    }

    [Fact]
    public void CheckboxChangeIsNotified()
    {
        var row = new DimensionCategoryRow(string.Empty, true);
        var changes = new List<string?>();
        row.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        row.Shown = false;

        Assert.Equal([nameof(DimensionCategoryRow.Shown)], changes);
        Assert.False(row.Shown);
    }

    [Fact]
    public void ResetReturnsTheCheckboxToTheStateOfTheActiveView()
    {
        var shown = new DimensionCategoryRow(string.Empty, true) { Shown = false };
        var hidden = new DimensionCategoryRow(string.Empty, false) { Shown = true };

        shown.Reset();
        hidden.Reset();

        Assert.True(shown.Shown);
        Assert.False(hidden.Shown);
    }

    [Fact]
    public void WithoutActiveViewTheCheckboxIsDisabledAndStaysUnchecked()
    {
        var row = new DimensionCategoryRow(string.Empty, null) { Shown = true };

        Assert.False(row.CanShow);
        Assert.False(row.Shown);
        Assert.Equal("Недоступно: нет активного вида", row.ShownTip);
        Assert.Contains("Показывать категорию", new DimensionCategoryRow(string.Empty, false).ShownTip);
    }
}
