using AutoDimensionModule.Core;
using System.Xml.Linq;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionStageDebugTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void DefaultsDisableDebugForEveryStageButKeepDimensionsAndTextVisible()
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();

        Assert.Equal(15, settings.DebugEnabled.Count);
        Assert.All(settings.DebugEnabled.Values, Assert.False);
        Assert.False(settings.DebugEnabled.ContainsKey(DimStep.Analysis));
        Assert.False(settings.AnyDebugEnabled);
        foreach (KeyValuePair<DimStep, bool> pair in settings.Shown)
        {
            Assert.Equal(pair.Key is DimStep.Dimensions or DimStep.Text, pair.Value);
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
            if (step == DimStep.Analysis)
            {
                continue;
            }

            DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
            settings.DebugEnabled[step] = debugEnabled;
            settings.Shown[step] = shown;

            Assert.True(settings.TrySave(path));
            DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

            bool expectedShown = shown && DimensionAlgorithmSettings.CanShowLayer(step, debugEnabled);
            Assert.Equal(debugEnabled, loaded.DebugEnabled[step]);
            Assert.Equal(debugEnabled, loaded.AnyDebugEnabled);
            Assert.Equal(expectedShown, loaded.Shown[step]);
            Assert.All(loaded.DebugEnabled.Where(pair => pair.Key != step), pair => Assert.False(pair.Value));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacyGlobalDebugMigratesPreviouslyShownStages(bool globalDebug)
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        File.WriteAllText(path, $"""
            <AutoDimensionAlgorithm>
              <Shown>
                <Rooms Value="{globalDebug}"/>
                <Layer Name="Contour" Value="true"/>
                <Layer Name="Text" Value="false"/>
              </Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(globalDebug, loaded.DebugEnabled[DimStep.Contour]);
        Assert.Equal(globalDebug, loaded.DebugEnabled[DimStep.Dimensions]);
        Assert.Equal(globalDebug, loaded.Shown[DimStep.Contour]);
        Assert.False(loaded.DebugEnabled[DimStep.Text]);
        Assert.False(loaded.DebugEnabled[DimStep.Weight]);
        Assert.False(loaded.Shown[DimStep.Text]);
        Assert.True(loaded.Shown[DimStep.Dimensions]);

        Assert.True(loaded.TrySave(path));
        Assert.Null(XDocument.Load(path).Root?.Element("Shown")?.Element("Rooms"));
        Assert.Equal(loaded.DebugEnabled, DimensionAlgorithmSettings.Load(path).DebugEnabled);
    }

    [Fact]
    public void EmptyDebugMarkerOverridesLegacyGlobalFlag()
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Shown>
                <Rooms Value="true"/>
                <Layer Name="Contour" Value="true"/>
              </Shown>
              <Debug/>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.False(loaded.AnyDebugEnabled);
        Assert.False(loaded.Shown[DimStep.Contour]);
        Assert.True(loaded.Shown[DimStep.Dimensions]);
        Assert.True(loaded.Shown[DimStep.Text]);
    }

    [Fact]
    public void DebugEntriesIgnoreUnknownAndAnalysisAndHonorFalse()
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Debug>
                <Step Name="Unknown" Value="true"/>
                <Step Name="999" Value="true"/>
                <Step Name="Analysis" Value="true"/>
                <Step Name="Contour" Value="false"/>
                <Step Name="SmallWinner" Value="true"/>
              </Debug>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(15, loaded.DebugEnabled.Count);
        Assert.True(loaded.DebugEnabled[DimStep.SmallRoom]);
        Assert.True(loaded.AnyDebugEnabled);
        Assert.False(loaded.DebugEnabled[DimStep.Contour]);
        Assert.False(loaded.Shown[DimStep.SmallRoom]);
    }

    [Fact]
    public void DefaultSaveWritesEmptyDebugMarker()
    {
        string path = Path.Combine(_temp.Create(), "settings.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();

        Assert.True(settings.TrySave(path));
        XElement? debug = XDocument.Load(path).Root?.Element("Debug");

        Assert.NotNull(debug);
        Assert.Empty(debug.Elements());
        Assert.False(DimensionAlgorithmSettings.Load(path).AnyDebugEnabled);
    }
}
