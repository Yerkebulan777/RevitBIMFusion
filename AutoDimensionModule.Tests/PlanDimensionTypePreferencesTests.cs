using AutoDimensionModule.Services;
using System.Xml.Linq;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class PlanDimensionTypePreferencesTests
{
    [Fact]
    public void TryLoadReturnsNullWhenFileIsMissing()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "missing.xml");
        Assert.Null(PlanDimensionTypePreferences.TryLoad(path));
    }

    [Fact]
    public void SaveThenLoadRoundtripsTypeNames()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimension.xml");
        var names = new PlanDimensionTypeNames("H-Linear", "V-Linear");

        Assert.True(PlanDimensionTypePreferences.TrySave(path, names));
        PlanDimensionTypeNames? loaded = PlanDimensionTypePreferences.TryLoad(path);

        Assert.NotNull(loaded);
        Assert.Equal("H-Linear", loaded.Value.Horizontal);
        Assert.Equal("V-Linear", loaded.Value.Vertical);
    }

    [Fact]
    public void TryLoadReturnsNullWhenXmlIsCorrupt()
    {
        string directory = CreateTemporaryDirectory();
        string path = Path.Combine(directory, "AutoDimension.xml");
        File.WriteAllText(path, "<not-xml");

        Assert.Null(PlanDimensionTypePreferences.TryLoad(path));
    }

    [Fact]
    public void IndexOfNameSelectsSavedTypeWhenPresent()
    {
        string[] types = ["A", "B", "C"];
        Assert.Equal(2, PlanDimensionTypePreferences.IndexOfName(types, "C"));
    }

    [Fact]
    public void IndexOfNameFallsBackToFirstWhenSavedTypeIsAbsent()
    {
        string[] types = ["A", "B"];
        Assert.Equal(0, PlanDimensionTypePreferences.IndexOfName(types, "Missing"));
        Assert.Equal(0, PlanDimensionTypePreferences.IndexOfName(types, null));
        Assert.Equal(0, PlanDimensionTypePreferences.IndexOfName(types, ""));
    }

    [Fact]
    public void SavedXmlUsesExpectedElementNames()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimension.xml");
        Assert.True(PlanDimensionTypePreferences.TrySave(path, new PlanDimensionTypeNames("Hor", "Ver")));

        XDocument document = XDocument.Load(path);
        Assert.Equal("AutoDimension", document.Root?.Name.LocalName);
        Assert.Equal("Hor", document.Root?.Element("HorizontalType")?.Value);
        Assert.Equal("Ver", document.Root?.Element("VerticalType")?.Value);
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RBF-DimPref-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        return directory;
    }
}
