using System.Xml.Linq;
using AutoDimensionModule.Settings;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanDimensionTypePreferencesTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void LoadLeavesTypeNamesEmptyWhenFileIsMissing()
    {
        string path = Path.Combine(_temp.Create(), "missing.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(string.Empty, settings.HorizontalTypeName);
        Assert.Equal(string.Empty, settings.VerticalTypeName);
    }

    [Fact]
    public void SaveThenLoadRoundtripsTypeNames()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.HorizontalTypeName = "H-Linear";
        settings.VerticalTypeName = "V-Linear";

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal("H-Linear", loaded.HorizontalTypeName);
        Assert.Equal("V-Linear", loaded.VerticalTypeName);
    }

    [Fact]
    public void IndexOfNameSelectsSavedTypeWhenPresent()
    {
        string[] types = ["A", "B", "C"];
        Assert.Equal(2, DimensionAlgorithmSettings.FindSavedTypeIndex(types, "C"));
    }

    [Fact]
    public void IndexOfNameFallsBackToFirstWhenSavedTypeIsAbsent()
    {
        string[] types = ["A", "B"];
        Assert.Equal(0, DimensionAlgorithmSettings.FindSavedTypeIndex(types, "Missing"));
        Assert.Equal(0, DimensionAlgorithmSettings.FindSavedTypeIndex(types, null));
        Assert.Equal(0, DimensionAlgorithmSettings.FindSavedTypeIndex(types, ""));
    }

    [Fact]
    public void SavedAlgorithmXmlUsesExpectedTypeElementNames()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.HorizontalTypeName = "Hor";
        settings.VerticalTypeName = "Ver";
        Assert.True(settings.TrySave(path));

        XDocument document = XDocument.Load(path);
        Assert.Equal("AutoDimensionAlgorithm", document.Root?.Name.LocalName);
        Assert.Equal("Hor", document.Root?.Element("HorizontalType")?.Value);
        Assert.Equal("Ver", document.Root?.Element("VerticalType")?.Value);
    }
}
