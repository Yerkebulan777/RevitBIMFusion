using AutoDimensionModule.Core;
using System.Reflection;
using Xunit;

namespace AutoDimensionModule.Tests;

// Apply не вызывается: он пишет в общие статические пороги, а тесты идут параллельно.
public sealed class DimensionAlgorithmSettingsTests
{
    [Fact]
    public void DefaultOrderRunsCrossMergeBeforeOpposite()
    {
        DimStep[] steps = [.. DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step)];

        Assert.Equal(Array.IndexOf(steps, DimStep.Offset) + 1, Array.IndexOf(steps, DimStep.Faces));
        Assert.True(Array.IndexOf(steps, DimStep.CrossMerge) < Array.IndexOf(steps, DimStep.Continue));
        Assert.Equal(Array.IndexOf(steps, DimStep.Nested) + 1, Array.IndexOf(steps, DimStep.Continue));
        Assert.Equal(Array.IndexOf(steps, DimStep.Winner) + 1, Array.IndexOf(steps, DimStep.Extend));
    }

    [Fact]
    public void DefaultOrderRunsCrossMergeBeforeNestedAndExtend()
    {
        DimStep[] steps = [.. DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step)];

        Assert.True(Array.IndexOf(steps, DimStep.CrossMerge) < Array.IndexOf(steps, DimStep.Nested));
        Assert.True(Array.IndexOf(steps, DimStep.Continue) < Array.IndexOf(steps, DimStep.Winner));
        Assert.Equal(steps.Length - 1, Array.IndexOf(steps, DimStep.Extend));
    }

    [Fact]
    public void CatalogCoversEveryThresholdPropertyOnce()
    {
        PropertyInfo[] properties = [.. typeof(DimensionThresholds)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(static property => property.CanWrite)];
        string[] catalog = [.. DimensionSettingsCatalog.Items.Select(static info => info.Name)];

        Assert.Equal(catalog.Length, catalog.Distinct().Count());
        Assert.Equal(properties.Select(static p => p.Name).OrderBy(static n => n), catalog.OrderBy(static n => n));
        foreach (PropertyInfo property in properties)
        {
            ThresholdInfo info = DimensionSettingsCatalog.Items.Single(item => item.Name == property.Name);
            Assert.Equal(property.PropertyType == typeof(int), info.Integer);
            Assert.NotEmpty(info.Steps);
            Assert.True(info.Accepts(DimensionAlgorithmSettings.DefaultOf(info.Name)), info.Name);
        }
    }

    [Fact]
    public void SaveThenLoadRoundtripsOrderEnabledAndValues()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int planStart = settings.Steps.FindIndex(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step));
        settings.Steps.Reverse(planStart, settings.Steps.Count - planStart);
        settings.Steps[0] = settings.Steps[0] with { Enabled = false };
        settings.Values[nameof(DimensionThresholds.CollinearGapMm)] = 750.5;
        settings.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)] = 3;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
        Assert.Equal(settings.Values, loaded.Values);
    }

    [Fact]
    public void SameAlgorithmIgnoresVisibilityButNotOrderEnabledOrValues()
    {
        DimensionAlgorithmSettings baseline = DimensionAlgorithmSettings.CreateDefault();

        DimensionAlgorithmSettings visibility = DimensionAlgorithmSettings.CreateDefault();
        visibility.Shown[DimStep.Offset] = true;
        visibility.RoomsShown = false;
        Assert.True(baseline.SameAlgorithm(visibility));

        DimensionAlgorithmSettings order = DimensionAlgorithmSettings.CreateDefault();
        order.Steps.Reverse(2, 2);
        Assert.False(baseline.SameAlgorithm(order));

        DimensionAlgorithmSettings enabled = DimensionAlgorithmSettings.CreateDefault();
        enabled.Steps[0] = enabled.Steps[0] with { Enabled = false };
        Assert.False(baseline.SameAlgorithm(enabled));

        DimensionAlgorithmSettings value = DimensionAlgorithmSettings.CreateDefault();
        value.Values[nameof(DimensionThresholds.CollinearGapMm)] += 1;
        Assert.False(baseline.SameAlgorithm(value));
    }

    [Fact]
    public void SaveWritesOnlyChangedThresholds()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.Values[nameof(DimensionThresholds.PerimeterOffsetMm)] = 12;

        Assert.True(settings.TrySave(path));

        string xml = File.ReadAllText(path);
        Assert.Contains("PerimeterOffsetMm", xml);
        Assert.DoesNotContain("CollinearGapMm", xml);
        Assert.DoesNotContain("<Shown", xml);
        Assert.DoesNotContain("<Steps", xml);
    }

    [Fact]
    public void SaveThenLoadRoundtripsLayerAndRoomVisibility()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.Shown[DimStep.Contour] = true;
        settings.Shown[DimStep.Dimensions] = false;
        settings.Shown[DimStep.Text] = false;
        settings.RoomsShown = false;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.Shown[DimStep.Contour]);
        Assert.False(loaded.Shown[DimStep.Weight]);
        Assert.False(loaded.Shown[DimStep.Dimensions]);
        Assert.False(loaded.Shown[DimStep.Text]);
        Assert.False(loaded.RoomsShown);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void LoadSkipsUnknownInvalidAndFixedEntries()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="Extra" Enabled="false"/>
                <Step Name="Contour" Enabled="false"/>
                <Step Name="Missing"/>
                <Step Name="RoomMerge"/>
                <Step Name="Shared" Enabled="false"/>
                <Step Name="Nested" Enabled="false"/>
                <Step Name="Extra"/>
              </Steps>
              <Thresholds>
                <Threshold Name="Unknown" Value="1"/>
                <Threshold Name="PerimeterGridCellMm" Value="0"/>
                <Threshold Name="PerimeterFacadeMaxWythes" Value="2.5"/>
                <Threshold Name="CollinearGapMm" Value="abc"/>
                <Threshold Name="PerimeterOffsetMm" Value="12,5"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        DimensionAlgorithmSettings defaults = DimensionAlgorithmSettings.CreateDefault();

        // Файл без Order: Встречные переезжают за Слияние попутных, Продолжение вдоль — сразу за ними, Выбор победителя — перед Дотягиванием и с их включением. Nested из файла выключен.
        DimStep[] expected = [DimStep.RoomMerge, DimStep.Weight, DimStep.Offset, DimStep.Faces, DimStep.Nested, DimStep.CrossMerge, DimStep.Continue, DimStep.Winner, DimStep.Extend];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Continue).Enabled);
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Winner).Enabled);
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Nested).Enabled);
        Assert.Equal(12.5, loaded.Values[nameof(DimensionThresholds.PerimeterOffsetMm)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.PerimeterGridCellMm)], loaded.Values[nameof(DimensionThresholds.PerimeterGridCellMm)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)], loaded.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.CollinearGapMm)], loaded.Values[nameof(DimensionThresholds.CollinearGapMm)]);
        Assert.False(loaded.Values.ContainsKey("Unknown"));
    }

    [Fact]
    public void LoadMapsLegacyContinuePerpThreshold()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Thresholds>
                <Threshold Name="OppositeCollinearPerpMm" Value="80"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(80, loaded.Values[nameof(DimensionThresholds.ContinueCollinearPerpMm)]);
        Assert.False(loaded.Values.ContainsKey("OppositeCollinearPerpMm"));
    }

    [Fact]
    public void LoadSplitsSavedExtendAndOffsetIntoTheirGroups()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps Order="2">
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Extend" Enabled="false"/>
                <Step Name="Offset"/>
                <Step Name="CrossMerge"/>
                <Step Name="Opposite"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        DimStep[] expected = [DimStep.Weight, DimStep.RoomMerge, DimStep.Offset, DimStep.Faces, DimStep.CrossMerge, DimStep.Nested, DimStep.Continue, DimStep.Winner, DimStep.Extend];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
    }

    [Fact]
    public void LoadSwapsExtendAndCrossMergeInVersionTwoFile()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps Order="2">
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Offset"/>
                <Step Name="Extend" Enabled="false"/>
                <Step Name="Nested"/>
                <Step Name="CrossMerge"/>
                <Step Name="Opposite"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step), loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" Order=\"1\"")]
    public void LoadMovesOppositeAfterCrossMergeInLegacyFile(string orderAttribute)
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, $"""
            <AutoDimensionAlgorithm>
              <Steps{orderAttribute}>
                <Step Name="Gap"/>
                <Step Name="RoomMerge"/>
                <Step Name="Offset"/>
                <Step Name="Extend"/>
                <Step Name="Weight"/>
                <Step Name="Opposite" Enabled="false"/>
                <Step Name="CrossMerge"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step), loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Winner).Enabled);
    }

    [Fact]
    public void LoadMovesExtendLastInVersionThreeFile()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps Order="3">
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Offset"/>
                <Step Name="CrossMerge"/>
                <Step Name="Nested"/>
                <Step Name="Extend" Enabled="false"/>
                <Step Name="Continue"/>
                <Step Name="Opposite"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step), loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
    }

    [Fact]
    public void LoadSwapsContinueAndOppositeInVersionFourFile()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps Order="4">
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Offset"/>
                <Step Name="CrossMerge"/>
                <Step Name="Nested"/>
                <Step Name="Continue" Enabled="false"/>
                <Step Name="Opposite"/>
                <Step Name="Extend"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step), loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Continue).Enabled);
    }

    [Fact]
    public void LoadKeepsSavedExtendBeforeWinner()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int winner = settings.Steps.FindIndex(static state => state.Step == DimStep.Winner);
        settings.Steps.Reverse(winner, 2);

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
    }

    [Fact]
    public void LoadKeepsWeightEnabledWhenLegacyGapIsOff()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps Order="2">
                <Step Name="Gap" Enabled="false"/>
                <Step Name="RoomMerge"/>
                <Step Name="Weight" Enabled="true"/>
              </Steps>
              <Shown>
                <Layer Name="Gap" Value="false"/>
                <Layer Name="Weight" Value="true"/>
              </Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimStep.Weight, loaded.Steps[0].Step);
        Assert.True(loaded.Steps.Single(static state => state.Step == DimStep.Weight).Enabled);
        Assert.True(loaded.Shown[DimStep.Weight]);
    }

    [Fact]
    public void LoadKeepsSavedOppositeBeforeCrossMerge()
    {
        string path = Path.Combine(CreateTemporaryDirectory(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int cross = settings.Steps.FindIndex(static state => state.Step == DimStep.CrossMerge);
        settings.Steps.Reverse(cross, 2);

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
    }

    [Fact]
    public void LoadReturnsDefaultsForMissingOrCorruptFile()
    {
        string directory = CreateTemporaryDirectory();
        string corrupt = Path.Combine(directory, "corrupt.xml");
        File.WriteAllText(corrupt, "<not-xml");
        DimensionAlgorithmSettings defaults = DimensionAlgorithmSettings.CreateDefault();

        foreach (string path in new[] { Path.Combine(directory, "missing.xml"), corrupt })
        {
            DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
            Assert.Equal(defaults.Steps, loaded.Steps);
            Assert.Equal(defaults.Values, loaded.Values);
        }
    }

    [Theory]
    [InlineData("1500", true, 1500)]
    [InlineData(" 12,5 ", true, 12.5)]
    [InlineData("-1", false, 0)]
    [InlineData("", false, 0)]
    [InlineData("NaN", false, 0)]
    public void TryParseAcceptsCommaAndRejectsOutOfRange(string text, bool expected, double value)
    {
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(static item => item.Name == nameof(DimensionThresholds.PerimeterOffsetMm));

        bool parsed = info.TryParse(text, out double actual);

        Assert.Equal(expected, parsed);
        if (expected)
        {
            Assert.Equal(value, actual);
        }
    }

    [Fact]
    public void IntThresholdIsBoxedAsInt32()
    {
        object boxed = DimensionAlgorithmSettings.TypedValue(typeof(int), 2.6);

        Assert.IsType<int>(boxed);
        Assert.Equal(3, boxed);
        Assert.IsType<double>(DimensionAlgorithmSettings.TypedValue(typeof(double), 2.6));
    }

    private static string CreateTemporaryDirectory()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"RBF-DimAlgo-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(directory);
        return directory;
    }
}
