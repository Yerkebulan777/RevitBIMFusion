using AutoDimensionModule.Core;
using System.Reflection;
using Xunit;

namespace AutoDimensionModule.Tests;

// Apply не вызывается: он пишет в общие статические пороги, а тесты идут параллельно.
public sealed class DimensionAlgorithmSettingsTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void DefaultOrderRunsRoomStepsThenPlanWithExtendBeforeWinner()
    {
        DimStep[] steps = [.. DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step)];

        Assert.Equal(Array.IndexOf(steps, DimStep.RoomMerge) + 1, Array.IndexOf(steps, DimStep.SmallRoom));
        Assert.Equal(Array.IndexOf(steps, DimStep.SmallRoom) + 1, Array.IndexOf(steps, DimStep.Faces));
        Assert.Equal(Array.IndexOf(steps, DimStep.Faces) + 1, Array.IndexOf(steps, DimStep.LongMerge));
        Assert.Equal(Array.IndexOf(steps, DimStep.LongMerge) + 1, Array.IndexOf(steps, DimStep.CrossMerge));
        Assert.Equal(Array.IndexOf(steps, DimStep.CrossMerge) + 1, Array.IndexOf(steps, DimStep.Extend));
        Assert.Equal(Array.IndexOf(steps, DimStep.Extend) + 1, Array.IndexOf(steps, DimStep.Winner));
        Assert.Equal(steps.Length - 1, Array.IndexOf(steps, DimStep.Winner));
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

    // Флажок анализа живёт только в сессии: в файл не пишется.
    [Fact]
    public void AnalysisIsOffByDefaultAndNeverSaved()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        Assert.False(settings.AnalysisEnabled);

        settings.AnalysisEnabled = true;
        Assert.True(settings.TrySave(path));
        Assert.DoesNotContain("Analysis", File.ReadAllText(path));
        Assert.False(DimensionAlgorithmSettings.Load(path).AnalysisEnabled);
    }

    [Fact]
    public void SaveThenLoadRoundtripsOrderEnabledAndValues()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int planStart = settings.Steps.FindIndex(static state => !DimensionSettingsCatalog.IsRoomStep(state.Step));
        settings.Steps.Reverse(0, planStart);
        settings.Steps[0] = settings.Steps[0] with { Enabled = false };
        settings.Values[nameof(DimensionThresholds.CollinearGapMm)] = 750.5;
        settings.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)] = 3;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
        Assert.Equal(settings.Values, loaded.Values);
    }

    [Fact]
    public void SaveWritesOnlyChangedThresholds()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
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
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.Shown[DimStep.Contour] = true;
        settings.Shown[DimStep.Dimensions] = false;
        settings.Shown[DimStep.Text] = false;
        settings.Shown[DimStep.Finish] = true;
        settings.DebugEnabled[DimStep.Contour] = true;
        settings.DebugEnabled[DimStep.Weight] = true;
        settings.DebugEnabled[DimStep.Finish] = true;
        settings.RoomCategoryShown = true;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.Shown[DimStep.Contour]);
        Assert.True(loaded.Shown[DimStep.Finish]);
        Assert.False(loaded.Shown[DimStep.Weight]);
        Assert.False(loaded.Shown[DimStep.Dimensions]);
        Assert.False(loaded.Shown[DimStep.Text]);
        Assert.Equal(settings.DebugEnabled, loaded.DebugEnabled);
        Assert.True(loaded.RoomCategoryShown);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Theory]
    [InlineData((int)DimStep.Faces)]
    public void JournalOnlyStageClearsSavedVisibilityButPreservesDebug(int stageNumber)
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        var step = (DimStep)stageNumber;
        string name = step.ToString();
        string xml = $"""
            <AutoDimensionAlgorithm>
              <Debug><Step Name="{name}" Value="true"/></Debug>
              <Shown><Layer Name="{name}" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """;
        File.WriteAllText(path, xml);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.DebugEnabled[step]);
        Assert.False(loaded.Shown[step]);
        Assert.False(DimensionAlgorithmSettings.CanShowLayer(step, debugEnabled: true));
        loaded.Shown[step] = true;
        Assert.True(loaded.TrySave(path));
        Assert.False(loaded.Shown[step]);

        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DebugEnabled[step]);
        Assert.False(reloaded.Shown[step]);
    }

    [Fact]
    public void DuplicateStagePreservesSavedVisibilityWithDebug()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        string xml = """
            <AutoDimensionAlgorithm>
              <Debug><Step Name="DupRef" Value="true"/></Debug>
              <Shown><Layer Name="DupRef" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """;
        File.WriteAllText(path, xml);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(loaded.DebugEnabled[DimStep.DupRef]);
        Assert.True(loaded.Shown[DimStep.DupRef]);
        Assert.True(loaded.TrySave(path));

        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DebugEnabled[DimStep.DupRef]);
        Assert.True(reloaded.Shown[DimStep.DupRef]);
    }

    [Fact]
    public void LegacyFinishLayerKeepsRoomCategoryUntilSaved()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Shown>
                <Layer Name="Finish" Value="true"/>
              </Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(loaded.RoomCategoryShown);
        Assert.False(loaded.Shown[DimStep.Finish]);

        // После сохранения файл уже новый: категория читается из своей галочки и не теряется.
        Assert.True(loaded.TrySave(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.RoomCategoryShown);
        Assert.False(reloaded.Shown[DimStep.Finish]);
    }

    // Категория без слоя 03: своя галочка переживает сохранение, слой 03 остаётся выключенным.
    [Fact]
    public void RoomCategoryAloneRoundTripsWithLayerOff()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.RoomCategoryShown = true;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.RoomCategoryShown);
        Assert.False(loaded.Shown[DimStep.Finish]);
    }

    // null — всё видно (журнал без Bind); нет ключа или false — скрыт.
    [Fact]
    public void LayerShownTreatsNullAsAllVisibleAndMissingKeyAsHidden()
    {
        Assert.True(DimensionAlgorithmSettings.LayerShown(null, DimStep.DupRef));

        var shown = new Dictionary<DimStep, bool> { [DimStep.DupRef] = true };
        Assert.True(DimensionAlgorithmSettings.LayerShown(shown, DimStep.DupRef));
        Assert.False(DimensionAlgorithmSettings.LayerShown(shown, DimStep.Weight));

        shown[DimStep.DupRef] = false;
        Assert.False(DimensionAlgorithmSettings.LayerShown(shown, DimStep.DupRef));
    }

    [Fact]
    public void LoadSkipsUnknownInvalidAndFixedEntries()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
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

        DimStep[] expected = [DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.SmallRoom, DimStep.Faces, DimStep.LongMerge, DimStep.CrossMerge, DimStep.Extend, DimStep.Winner];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.True(loaded.Steps.Single(static state => state.Step == DimStep.Winner).Enabled);
        Assert.Equal(12.5, loaded.Values[nameof(DimensionThresholds.PerimeterOffsetMm)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.PerimeterGridCellMm)], loaded.Values[nameof(DimensionThresholds.PerimeterGridCellMm)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)], loaded.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.CollinearGapMm)], loaded.Values[nameof(DimensionThresholds.CollinearGapMm)]);
        Assert.False(loaded.Values.ContainsKey("Unknown"));
    }

    [Fact]
    public void LoadKeepsSavedPlanExtendBeforeWinner()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Offset"/>
                <Step Name="Faces"/>
                <Step Name="LongMerge"/>
                <Step Name="CrossMerge"/>
                <Step Name="Extend" Enabled="false"/>
                <Step Name="Winner"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        DimStep[] expected = [DimStep.Weight, DimStep.RoomMerge, DimStep.SmallRoom, DimStep.Offset, DimStep.Faces, DimStep.LongMerge, DimStep.CrossMerge, DimStep.Extend, DimStep.Winner];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
    }

    // Старое имя шага 07 в XML читается как SmallRoom.
    [Fact]
    public void LoadMapsLegacySmallWinnerStepName()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Offset"/>
                <Step Name="SmallWinner" Enabled="false"/>
                <Step Name="Extend"/>
                <Step Name="Faces"/>
                <Step Name="LongMerge"/>
                <Step Name="CrossMerge"/>
                <Step Name="Winner"/>
              </Steps>
              <Shown>
                <Layer Name="SmallWinner" Value="true"/>
              </Shown>
              <Debug>
                <Step Name="SmallWinner" Value="true"/>
              </Debug>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Contains(loaded.Steps, static state => state.Step == DimStep.SmallRoom && !state.Enabled);
        Assert.True(loaded.Shown[DimStep.SmallRoom]);
    }

    [Fact]
    public void LoadPlacesSeveralMissingStepsInDefaultOrder()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, "<AutoDimensionAlgorithm><Steps><Step Name=\"Winner\" Enabled=\"false\"/></Steps></AutoDimensionAlgorithm>");

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step), loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Winner).Enabled);
    }

    [Fact]
    public void LoadKeepsSavedOrderOfOffsetAndRoomMerge()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int offset = settings.Steps.FindIndex(static state => state.Step == DimStep.Offset);
        settings.Steps.Reverse(offset, 2);

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
    }

    [Fact]
    public void LoadKeepsSavedOppositeBeforeCrossMerge()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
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
        string directory = _temp.Create();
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
}
