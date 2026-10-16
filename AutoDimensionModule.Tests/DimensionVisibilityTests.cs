using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionVisibilityTests
{
    [Fact]
    public void EnablingDebugDoesNotShowLayerAndDisablingClearsIt()
    {
        var visibility = new DimensionVisibility(DimStep.Contour);

        visibility = visibility.WithShown(true);
        Assert.False(visibility.Shown);
        visibility = visibility.WithDebug(true);
        Assert.True(visibility.CanShow);
        Assert.False(visibility.Shown);
        visibility = visibility.WithShown(true);
        Assert.True(visibility.Shown);
        visibility = visibility.WithDebug(false);
        Assert.False(visibility.CanShow);
        Assert.False(visibility.Shown);
        Assert.False(visibility.WithDebug(true).Shown);
    }

    [Fact]
    public void JournalOnlyStageCanEnableCategoriesButNeverItsLayer()
    {
        var visibility = new DimensionVisibility(DimStep.Faces, true, true);
        var categories = DimensionVisibility.Categories([visibility.DebugEnabled], true, false);

        Assert.False(visibility.CanShow);
        Assert.False(visibility.Shown);
        Assert.True(categories.CanShow);
        Assert.True(categories.Rooms);
        Assert.False(categories.Dimensions);
    }

    [Fact]
    public void LastDebugClearsCategoriesAndEnablingAgainDoesNotRestoreThem()
    {
        var categories = DimensionVisibility.Categories([true, false], true, true);
        Assert.True(categories.Rooms);
        Assert.True(categories.Dimensions);

        categories = DimensionVisibility.Categories([false, false], categories.Rooms, categories.Dimensions);
        Assert.False(categories.CanShow);
        Assert.False(categories.Rooms);
        Assert.False(categories.Dimensions);

        categories = DimensionVisibility.Categories([false, true], categories.Rooms, categories.Dimensions);
        Assert.True(categories.CanShow);
        Assert.False(categories.Rooms);
        Assert.False(categories.Dimensions);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CategoriesAreIndependentFromEachOtherAndStageVisibility(bool rooms, bool dimensions)
    {
        var visibility = new DimensionVisibility(DimStep.Contour, true);
        var categories = DimensionVisibility.Categories([visibility.DebugEnabled], rooms, dimensions);

        Assert.False(visibility.Shown);
        Assert.Equal(rooms, categories.Rooms);
        Assert.Equal(dimensions, categories.Dimensions);
    }

    [Fact]
    public void DefaultOrderPreservesVisibilityAndRestoresExecutionDefaults()
    {
        List<DimStep> defaultOrder = [.. DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step)];
        List<StepRow> rows = [new(DimStep.Contour, string.Empty), .. defaultOrder.Select(static step => new StepRow(step, string.Empty)), new(DimStep.DupRef, string.Empty), new(DimStep.Lines, string.Empty), new(DimStep.Analysis, string.Empty)];
        int finishAt = 1 + DimensionSettingsCatalog.PreparationSteps.Length;
        rows.Insert(finishAt, new StepRow(DimStep.Finish, string.Empty));
        rows[^1].Enabled = !DimensionAlgorithmSettings.AnalysisThisSession;
        rows[1].Enabled = false;
        rows[^3].Enabled = false;
        rows[^2].Enabled = false;
        StepRow lastDebug = rows.Single(static row => row.Step == DimStep.CrossMerge);
        lastDebug.DebugEnabled = true;
        lastDebug.Shown = true;
        var categories = DimensionVisibility.Categories(rows.Select(static row => row.DebugEnabled), true, true);
        int categoryUpdates = 0;
        foreach (StepRow row in rows)
        {
            row.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(StepRow.DebugEnabled))
                {
                    categoryUpdates++;
                    categories = DimensionVisibility.Categories(rows.Select(static item => item.DebugEnabled), categories.Rooms, categories.Dimensions);
                }
            };
        }
        int roomStart = rows.FindIndex(static row => DimensionSettingsCatalog.IsRoomStep(row.Step));
        (rows[roomStart], rows[roomStart + 1]) = (rows[roomStart + 1], rows[roomStart]);
        var original = rows.ToDictionary(static row => row.Step);

        StepRow.RestoreDefaultOrder(rows);

        Assert.Equal(defaultOrder, rows.Where(static row => row.IsMovable).Select(static row => row.Step));
        Assert.Equal(DimStep.Finish, rows[finishAt].Step);
        Assert.All(rows, row => Assert.Same(original[row.Step], row));
        Assert.Equal(DimensionAlgorithmSettings.AnalysisThisSession, rows[^1].Enabled);
        Assert.True(rows[1].Enabled);
        Assert.True(rows[^3].Enabled);
        Assert.True(rows[^2].Enabled);
        Assert.True(lastDebug.DebugEnabled);
        Assert.True(lastDebug.Shown);
        Assert.True(categories.Rooms);
        Assert.True(categories.Dimensions);
        Assert.Equal(0, categoryUpdates);
    }

    [Fact]
    public void SettingsNormalizationMatchesRowTransitionsOnLoadAndSave()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "settings.xml");
        foreach (DimStep step in Enum.GetValues<DimStep>())
        {
            DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
            var row = new StepRow(step, string.Empty) { Enabled = settings.IsEnabled(step), DebugEnabled = true, Shown = true };
            settings.DebugEnabled[step] = true;
            settings.Shown[step] = true;
            settings.RoomCategoryShown = true;
            Assert.True(settings.TrySave(path));
            DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
            Assert.Equal(step != DimStep.Faces && loaded.IsEnabled(step), loaded.Shown[step]);
            Assert.Equal(row.Shown, loaded.Shown[step]);
            Assert.Equal(loaded.IsEnabled(step), loaded.RoomCategoryShown);
            Assert.False(loaded.DimensionsCategoryShown);

            settings.DebugEnabled[step] = false;
            Assert.True(settings.TrySave(path));
            loaded = DimensionAlgorithmSettings.Load(path);
            Assert.False(loaded.RoomCategoryShown);
            Assert.False(loaded.DimensionsCategoryShown);
            Assert.All(loaded.Shown.Values, Assert.False);
        }
    }
}
