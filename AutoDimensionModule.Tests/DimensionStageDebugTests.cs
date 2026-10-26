using AutoDimensionModule.Core;
using System.Xml.Linq;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionStageDebugTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void DefaultsDisableDebugAndHideEveryLayer()
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();

        Assert.All(settings.DebugEnabled.Values, Assert.False);
        Assert.True(settings.DebugEnabled.ContainsKey(DimStep.Analysis));
        Assert.False(settings.AnyDebugEnabled);
        foreach (KeyValuePair<DimStep, bool> pair in settings.Shown)
        {
            Assert.False(pair.Value);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SaveAndLoadKeepStageDebugIndependentFromPermittedVisibility(bool debugEnabled, bool shown)
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        foreach (DimStep step in Enum.GetValues<DimStep>())
        {
            DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
            settings.DebugEnabled[step] = debugEnabled;
            settings.Shown[step] = shown;

            Assert.True(settings.TrySave(path));
            DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

            bool expectedDebug = debugEnabled && loaded.IsEnabled(step);
            bool expectedShown = shown && DimensionAlgorithmSettings.CanShowLayer(step, expectedDebug);
            Assert.Equal(expectedDebug, loaded.DebugEnabled[step]);
            Assert.Equal(expectedDebug, loaded.AnyDebugEnabled);
            Assert.Equal(expectedShown, loaded.Shown[step]);
            // Прежняя отладка 14 «Общие грани и размеры» при загрузке включает и новый этап 15 «Создание размеров».
            DimStep legacyPair = step == DimStep.Dimensions ? DimStep.Creation : step;
            Assert.All(loaded.DebugEnabled.Where(pair => pair.Key != step && pair.Key != legacyPair), pair => Assert.False(pair.Value));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CategoriesDoNotDependOnDebug(bool debugEnabled)
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.RoomCategoryShown = true;
        settings.DimensionsCategoryShown = true;
        settings.DebugEnabled[DimStep.Contour] = debugEnabled;
        Assert.True(settings.TrySave(path));

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(loaded.RoomCategoryShown);
        Assert.True(loaded.DimensionsCategoryShown);
    }

    [Fact]
    public void DebugEntriesIgnoreUnknownAndHonorAnalysisAndFalse()
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Debug>
                <Step Name="Unknown" Value="true"/>
                <Step Name="999" Value="true"/>
                <Step Name="Analysis" Value="true"/>
                <Step Name="Contour" Value="false"/>
                <Step Name="SmallRoom" Value="true"/>
              </Debug>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(Enum.GetValues<DimStep>().Length, loaded.DebugEnabled.Count);
        Assert.False(loaded.DebugEnabled[DimStep.Analysis]);
        Assert.True(loaded.DebugEnabled[DimStep.SmallRoom]);
        Assert.True(loaded.AnyDebugEnabled);
        Assert.False(loaded.DebugEnabled[DimStep.Contour]);
        Assert.False(loaded.Shown[DimStep.SmallRoom]);
    }

    [Fact]
    public void DefaultSaveOmitsDebug()
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();

        Assert.True(settings.TrySave(path));

        Assert.Null(XDocument.Load(path).Root?.Element("Debug"));
        Assert.False(DimensionAlgorithmSettings.Load(path).AnyDebugEnabled);
    }
}
