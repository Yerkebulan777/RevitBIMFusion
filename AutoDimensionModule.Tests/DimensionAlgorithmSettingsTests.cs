using AutoDimensionModule.Core;
using System.Reflection;
using Xunit;

namespace AutoDimensionModule.Tests;

public sealed class DimensionAlgorithmSettingsTests : IDisposable
{
    [Fact]
    public void DisabledStagesClearDependentFlagsOnLoadAndSave()
    {
        string path = Path.Combine(_temp.Create(), "disabled.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <DupRef Enabled="false"/>
              <Steps><Step Name="CrossMerge" Enabled="false"/></Steps>
              <Debug><Step Name="DupRef"/><Step Name="CrossMerge"/><Step Name="Analysis"/></Debug>
              <Shown><Layer Name="DupRef"/><Layer Name="CrossMerge"/><Layer Name="Analysis"/><RoomCategory/></Shown>
              <DimensionsCategory/>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.False(settings.IsEnabled(DimStep.DupRef));
        Assert.All(settings.DebugEnabled.Values, Assert.False);
        Assert.All(settings.Shown.Values, Assert.False);
        Assert.True(settings.RoomCategoryShown);
        Assert.True(settings.DimensionsCategoryShown);
        settings.DebugEnabled[DimStep.CrossMerge] = true;
        settings.Shown[DimStep.CrossMerge] = true;
        Assert.True(settings.TrySave(path));
        Assert.False(settings.DebugEnabled[DimStep.CrossMerge]);
        string saved = File.ReadAllText(path);
        Assert.Contains("<DupRef Enabled=\"false\"", saved);
        Assert.All(DimensionAlgorithmSettings.Load(path).DebugEnabled.Values, Assert.False);
        settings.LineSelectionEnabled = true;
        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings enabled = DimensionAlgorithmSettings.Load(path);
        Assert.True(enabled.IsEnabled(DimStep.DupRef));
        Assert.DoesNotContain("<DupRef", File.ReadAllText(path));
    }

    [Fact]
    public void LoadIgnoresRetiredLinesStage()
    {
        string path = Path.Combine(_temp.Create(), "retired-lines.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Lines Enabled="false"/>
              <Debug><Step Name="Lines" Value="true"/></Debug>
              <Shown><Layer Name="Lines" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);

        Assert.All(settings.DebugEnabled.Values, Assert.False);
        Assert.All(settings.Shown.Values, Assert.False);
        Assert.True(settings.TrySave(path));
        Assert.DoesNotContain("Lines", File.ReadAllText(path));
    }

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void LegacyXmlAddsCornerStageBeforeTheOtherRoomSteps()
    {
        string path = Path.Combine(_temp.Create(), "before-corners.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps><Step Name="Weight"/><Step Name="Offset"/><Step Name="RoomMerge"/></Steps>
              <Debug><Step Name="RoomMerge" Value="true"/></Debug>
              <Shown><Layer Name="RoomMerge" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        DimStepState corners = loaded.GetStepsInGroup(StageGroup.Room).First();
        Assert.Equal("CornerJoin", corners.Step.ToString());
        Assert.True(corners.Enabled);
        Assert.False(loaded.DebugEnabled[corners.Step]);
        Assert.False(loaded.Shown[corners.Step]);
        loaded.DebugEnabled[corners.Step] = true;
        loaded.Shown[corners.Step] = true;
        loaded.DebugEnabled[DimStep.RoomMerge] = false;
        loaded.Shown[DimStep.RoomMerge] = false;
        Assert.True(loaded.TrySave(path));
        DimensionAlgorithmSettings restored = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(loaded.Steps, restored.Steps);
        Assert.True(restored.DebugEnabled[corners.Step]);
        Assert.True(restored.Shown[corners.Step]);
        Assert.False(restored.DebugEnabled[DimStep.RoomMerge]);
    }

    [Fact]
    public void SummaryListsUiNumbersOfDisabledDebugAndShownStages()
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int merge = settings.Steps.FindIndex(static state => state.Step == DimStep.CrossMerge);
        settings.Steps[merge] = settings.Steps[merge] with { Enabled = false };
        foreach (DimStep step in settings.Shown.Keys.ToArray())
        {
            settings.Shown[step] = step == DimStep.Text;
        }

        settings.DebugEnabled[DimStep.Dimensions] = true;
        settings.DebugEnabled[DimStep.Text] = true;
        settings.PlanningEnabled = true;
        settings.AnalysisEnabled = false;
        settings.RoomCategoryShown = false;
        settings.DimensionsCategoryShown = true;

        Assert.Equal("Settings: disabled 11,17; debug 14,16; visible 16; categories: rooms no, dimensions yes.", settings.DescribeSettings());
    }

    [Fact]
    public void CornerStitchDefaultsToThirtyThroughOneHundredTwentyDegrees()
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        Assert.Equal(30, settings.Values[nameof(DimensionThresholds.RoomCornerStitchMinDeg)]);
        Assert.Equal(120, settings.Values[nameof(DimensionThresholds.RoomCornerStitchMaxDeg)]);
        ThresholdInfo upperAngle = DimensionSettingsCatalog.Items.Single(static info => info.Name == nameof(DimensionThresholds.RoomCornerStitchMaxDeg));
        Assert.True(upperAngle.TryParse("120", out double parsed));
        Assert.Equal(120, parsed);

        string path = Path.Combine(_temp.Create(), "corner-angle.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Thresholds><Threshold Name="RoomCornerStitchMaxDeg" Value="120"/></Thresholds>
            </AutoDimensionAlgorithm>
            """);
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(120, loaded.Values[nameof(DimensionThresholds.RoomCornerStitchMaxDeg)]);
        Assert.True(loaded.TrySave(path));
        Assert.Equal(120, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.RoomCornerStitchMaxDeg)]);
    }

    [Theory]
    [InlineData("Winner", "DupRef")]
    [InlineData("DupRef", "Winner")]
    public void LegacyDebugAndShownMergeRegardlessOfElementOrder(string enabled, string disabled)
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, $"""
            <AutoDimensionAlgorithm>
              <Steps><Step Name="Winner" Enabled="false"/></Steps>
              <Debug><Step Name="{enabled}" Value="true"/><Step Name="{disabled}" Value="false"/></Debug>
              <Shown><Layer Name="{enabled}" Value="true"/><Layer Name="{disabled}" Value="false"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.DebugEnabled[DimStep.DupRef]);
        Assert.True(loaded.Shown[DimStep.DupRef]);
        Assert.DoesNotContain(loaded.Steps, static state => state.Step == DimStep.DupRef);
        Assert.True(loaded.TrySave(path));
        Assert.DoesNotContain("Winner", File.ReadAllText(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DebugEnabled[DimStep.DupRef]);
        Assert.True(reloaded.Shown[DimStep.DupRef]);
    }

    [Fact]
    public void LoadRetiresCollinearStageButKeepsCombinedStateAndThresholds()
    {
        string path = Path.Combine(_temp.Create(), "legacy.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps><Step Name="LongMerge"/><Step Name="CrossMerge" Enabled="false"/></Steps>
              <Thresholds>
                <Threshold Name="CollinearMergePerpMm" Value="420"/>
                <Threshold Name="CollinearMergeSameShiftPerpMm" Value="650"/>
                <Threshold Name="BrickworkMergePerpMm" Value="4000"/>
              </Thresholds>
              <Debug><Step Name="LongMerge" Value="true"/></Debug>
              <Shown><Layer Name="LongMerge" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.False(loaded.Steps.Single(state => state.Step == DimStep.CrossMerge).Enabled);
        Assert.False(loaded.Values.ContainsKey("CollinearMergePerpMm"));
        Assert.False(loaded.Values.ContainsKey("CollinearMergeSameShiftPerpMm"));
        Assert.Equal(4000, loaded.Values[nameof(DimensionThresholds.BrickworkMergePerpMm)]);
        Assert.False(loaded.DebugEnabled[DimStep.CrossMerge]);
        Assert.False(loaded.Shown[DimStep.CrossMerge]);
        Assert.True(loaded.TrySave(path));
        Assert.DoesNotContain("LongMerge", File.ReadAllText(path));
    }

    [Fact]
    public void LegacyResultMinimumMigratesOnceAndKeepsCustomValueAfterSave()
    {
        string path = Path.Combine(_temp.Create(), "result-migration.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Thresholds>
                <Threshold Name="MergeResultMinScore" Value="2.5"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);
        DimensionAlgorithmSettings migrated = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(1.5, migrated.Values[nameof(DimensionThresholds.MergeResultMinScore)]);
        migrated.Values[nameof(DimensionThresholds.MergeResultMinScore)] = 3;
        Assert.True(migrated.TrySave(path));
        Assert.Equal(3, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergeResultMinScore)]);
    }

    [Fact]
    public void LegacyLineMinimumsMigrateOnceAndKeepCustomValueAfterSave()
    {
        string path = Path.Combine(_temp.Create(), "line-migration.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Thresholds>
                <Threshold Name="MergeLineMinScore" Value="4"/>
                <Threshold Name="MergeMinScore" Value="12"/>
                <Threshold Name="BrickworkMergePerpMm" Value="4000"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);
        DimensionAlgorithmSettings migrated = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(5, migrated.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
        Assert.Equal(8.5, migrated.Values[nameof(DimensionThresholds.MergeMinScore)]);
        Assert.Equal(4000, migrated.Values[nameof(DimensionThresholds.BrickworkMergePerpMm)]);
        migrated.Values[nameof(DimensionThresholds.MergeLineMinScore)] = 3;
        migrated.Values[nameof(DimensionThresholds.MergeMinScore)] = 11;
        Assert.True(migrated.TrySave(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(3, reloaded.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
        Assert.Equal(11, reloaded.Values[nameof(DimensionThresholds.MergeMinScore)]);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(8)]
    [InlineData(12.5)]
    public void LegacyPairMinimumMigratesOnceAndKeepsOtherSettings(double oldMinimum)
    {
        string path = Path.Combine(_temp.Create(), "pair-migration.xml");
        File.WriteAllText(path, $"""
            <AutoDimensionAlgorithm>
              <Thresholds>
                <Threshold Name="MergePairMinScore" Value="{ThresholdInfo.Format(oldMinimum)}"/>
                <Threshold Name="BrickworkMergePerpMm" Value="4000"/>
              </Thresholds>
              <HorizontalType>Custom H</HorizontalType><VerticalType>Custom V</VerticalType>
            </AutoDimensionAlgorithm>
            """);
        DimensionAlgorithmSettings migrated = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(5, migrated.Values[nameof(DimensionThresholds.MergePairMinScore)]);
        Assert.Equal(4000, migrated.Values[nameof(DimensionThresholds.BrickworkMergePerpMm)]);
        Assert.Equal("Custom H", migrated.HorizontalTypeName);
        Assert.Equal("Custom V", migrated.VerticalTypeName);
        Assert.True(migrated.TrySave(path));
        Assert.Equal(5, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergePairMinScore)]);
        migrated.Values[nameof(DimensionThresholds.MergePairMinScore)] = 4.5;
        Assert.True(migrated.TrySave(path));
        Assert.Equal(4.5, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergePairMinScore)]);
    }
    [Fact]
    public void LegacyCapValuesClampToNewMaximumInsteadOfResettingToDefault()
    {
        string path = Path.Combine(_temp.Create(), "legacy-caps.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm PairScoreVersion="2" ResultScoreVersion="2" LineScoreVersion="4">
              <Thresholds>
                <Threshold Name="MergeMinScore" Value="17.5"/>
                <Threshold Name="MergePairMinScore" Value="12.5"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(17, loaded.Values[nameof(DimensionThresholds.MergeMinScore)]);
        Assert.Equal(8, loaded.Values[nameof(DimensionThresholds.MergePairMinScore)]);
    }

    [Fact]
    public void ValuesAboveLegacyCapStillFallBackToDefault()
    {
        string path = Path.Combine(_temp.Create(), "above-legacy.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm PairScoreVersion="2" ResultScoreVersion="2" LineScoreVersion="4">
              <Thresholds>
                <Threshold Name="MergeMinScore" Value="18.5"/>
                <Threshold Name="MergePairMinScore" Value="13.5"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(DimensionAlgorithmSettings.GetDefaultValue(nameof(DimensionThresholds.MergeMinScore)), loaded.Values[nameof(DimensionThresholds.MergeMinScore)]);
        Assert.Equal(DimensionAlgorithmSettings.GetDefaultValue(nameof(DimensionThresholds.MergePairMinScore)), loaded.Values[nameof(DimensionThresholds.MergePairMinScore)]);
    }

    [Fact]
    public void LoadUsesCustomOrderOnlyInDebugAndKeepsEnabledFlags()
    {
        string path = Path.Combine(_temp.Create(), "order.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="Faces" Enabled="false"/>
                <Step Name="Weight"/>
                <Step Name="Offset"/>
                <Step Name="Extend" Scope="Room"/>
                <Step Name="SmallRoom"/>
                <Step Name="RoomMerge"/>
                <Step Name="CrossMerge" Enabled="false"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
#if DEBUG
        DimStep[] expected = [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.Extend, DimStep.SmallRoom, DimStep.RoomMerge, DimStep.CrossMerge];
#else
        DimStep[] expected = [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom, DimStep.CrossMerge];
#endif
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.Equal(expected[1..^1], loaded.GetStepsInGroup(StageGroup.Room).Select(static state => state.Step));
        Assert.True(loaded.IsEnabled(DimStep.Faces));
        Assert.False(loaded.IsEnabled(DimStep.CrossMerge));
        Assert.True(loaded.TrySave(path));
        Assert.Equal(loaded.Steps, DimensionAlgorithmSettings.Load(path).Steps);
    }

    [Fact]
    public void DefaultOrderExtendsEachRoomBeforePairPass()
    {
        DimStep[] steps = [.. DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step)];

        Assert.Equal(Array.IndexOf(steps, DimStep.RoomMerge) + 1, Array.IndexOf(steps, DimStep.Extend));
        Assert.Equal(Array.IndexOf(steps, DimStep.Extend) + 1, Array.IndexOf(steps, DimStep.SmallRoom));
        Assert.Equal(DimStep.Faces, steps[0]);
        Assert.Equal(Array.IndexOf(steps, DimStep.SmallRoom) + 1, Array.IndexOf(steps, DimStep.CrossMerge));
    }

    [Fact]
    public void LegacyFacesMoveBeforeRoomsAndKeepFlagsAndRoomOrder()
    {
        string path = Path.Combine(_temp.Create(), "faces.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="Offset" Enabled="false"/>
                <Step Name="Weight"/>
                <Step Name="RoomMerge"/>
                <Step Name="Extend" Scope="Room"/>
                <Step Name="SmallRoom"/>
                <Step Name="CrossMerge" Enabled="false"/>
                <Step Name="Faces" Enabled="false"/>
              </Steps>
              <Debug><Step Name="Faces" Value="true"/></Debug>
              <Shown><Layer Name="Faces" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(new DimStepState(DimStep.Faces, true), loaded.Steps[0]);
        DimStep firstRoomStep = DimensionAlgorithmSettings.CanReorderSteps ? DimStep.Offset : DimStep.Weight;
        Assert.Equal(DimStep.CornerJoin, loaded.Steps[1].Step);
        Assert.Equal(firstRoomStep, loaded.Steps[2].Step);
        Assert.True(loaded.Steps[1].Enabled);
        Assert.Equal(new DimStepState(DimStep.CrossMerge, false), loaded.Steps[^1]);
        Assert.True(loaded.DebugEnabled[DimStep.Faces]);
        Assert.False(loaded.Shown[DimStep.Faces]);
        Assert.True(loaded.TrySave(path));
        Assert.Equal(loaded.Steps, DimensionAlgorithmSettings.Load(path).Steps);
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
            Assert.True(info.IsValidValue(DimensionAlgorithmSettings.GetDefaultValue(info.Name)), info.Name);
        }
    }

    [Fact]
    public void AnalysisCanBeExplicitlyEnabledInXmlForWorkerRuns()
    {
        string path = Path.Combine(_temp.Create(), "worker.xml");
        File.WriteAllText(path, "<AutoDimensionAlgorithm><Analysis Enabled=\"true\" /></AutoDimensionAlgorithm>");
        Assert.True(DimensionAlgorithmSettings.Load(path).AnalysisEnabled);
    }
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
        if (DimensionAlgorithmSettings.CanReorderSteps)
        {
            int roomStart = settings.Steps.FindIndex(static state => DimensionSettingsCatalog.IsRoomStep(state.Step));
            settings.Steps.Reverse(roomStart, DimensionSettingsCatalog.RoomSteps.Length);
        }
        int merge = settings.Steps.FindIndex(static state => state.Step == DimStep.CrossMerge);
        settings.Steps[merge] = settings.Steps[merge] with { Enabled = false };
        settings.Values[nameof(DimensionThresholds.CollinearGapMm)] = 750.5;
        settings.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)] = 3;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
        Assert.Equal(settings.Values, loaded.Values);
    }

    [Fact]
    public void PlanningIsOffByDefaultAndRoundTrips()
    {
        string path = Path.Combine(_temp.Create(), "planning.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.False(settings.PlanningEnabled);

        settings.PlanningEnabled = true;
        Assert.True(settings.TrySave(path));
        Assert.True(DimensionAlgorithmSettings.Load(path).PlanningEnabled);

        settings.PlanningEnabled = false;
        Assert.True(settings.TrySave(path));
        Assert.DoesNotContain("Planning", File.ReadAllText(path));
        Assert.False(DimensionAlgorithmSettings.Load(path).PlanningEnabled);
    }

    [Fact]
    public void DimensionsCategoryFallsBackToStage12LayerInOldFiles()
    {
        string path = Path.Combine(_temp.Create(), "legacy.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Debug><Step Name="Dimensions" Value="true"/></Debug>
              <Shown><Layer Name="Dimensions" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(loaded.DimensionsCategoryShown);
        Assert.True(loaded.Shown[DimStep.Dimensions]);

        Assert.True(loaded.TrySave(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DimensionsCategoryShown);
        Assert.True(reloaded.Shown[DimStep.Dimensions]);
    }

    [Fact]
    public void LegacyDimensionsDebugAlsoEnablesCreationStage()
    {
        string path = Path.Combine(_temp.Create(), "legacy.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Debug><Step Name="Dimensions" Value="true"/></Debug>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.DebugEnabled[DimStep.Dimensions]);
        Assert.True(loaded.DebugEnabled[DimStep.Creation]);
        Assert.False(loaded.Shown[DimStep.Creation]);
    }

    [Fact]
    public void LegacyDimensionsCategoryNeedsStage12Debug()
    {
        string path = Path.Combine(_temp.Create(), "legacy.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Shown><Layer Name="Dimensions" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.False(loaded.Shown[DimStep.Dimensions]);
        Assert.False(loaded.DimensionsCategoryShown);
    }

    [Fact]
    public void HiddenDimensionsCategoryStaysHiddenWhenStage12LayerIsVisible()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.DebugEnabled[DimStep.Dimensions] = true;
        settings.Shown[DimStep.Dimensions] = true;
        settings.DimensionsCategoryShown = false;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.Shown[DimStep.Dimensions]);
        Assert.False(loaded.DimensionsCategoryShown);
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
    [InlineData((int)DimStep.Faces, false)]
    [InlineData((int)DimStep.Creation, false)]
    [InlineData((int)DimStep.DupRef, true)]
    public void StageVisibilityHonorsJournalOnlyWithDebug(int stageNumber, bool expectedShown)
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
        Assert.Equal(expectedShown, loaded.Shown[step]);
        Assert.True(loaded.TrySave(path));

        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DebugEnabled[step]);
        Assert.Equal(expectedShown, reloaded.Shown[step]);
    }

    [Fact]
    public void RoomCategoryAloneRoundTripsWithLayerOff()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.RoomCategoryShown = true;
        settings.DebugEnabled[DimStep.Contour] = true;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.RoomCategoryShown);
        Assert.False(loaded.Shown[DimStep.Finish]);
    }

    [Fact]
    public void LayerShownTreatsNullAsAllVisibleAndMissingKeyAsHidden()
    {
        Assert.True(DimensionAlgorithmSettings.IsLayerShown(null, DimStep.DupRef));

        var shown = new Dictionary<DimStep, bool> { [DimStep.DupRef] = true };
        Assert.True(DimensionAlgorithmSettings.IsLayerShown(shown, DimStep.DupRef));
        Assert.False(DimensionAlgorithmSettings.IsLayerShown(shown, DimStep.Weight));

        shown[DimStep.DupRef] = false;
        Assert.False(DimensionAlgorithmSettings.IsLayerShown(shown, DimStep.DupRef));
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

        DimStep[] expected = [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom, DimStep.CrossMerge];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.DoesNotContain(loaded.Steps, static state => state.Step == DimStep.DupRef);
        Assert.Equal(12.5, loaded.Values[nameof(DimensionThresholds.PerimeterOffsetMm)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.PerimeterGridCellMm)], loaded.Values[nameof(DimensionThresholds.PerimeterGridCellMm)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)], loaded.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)]);
        Assert.Equal(defaults.Values[nameof(DimensionThresholds.CollinearGapMm)], loaded.Values[nameof(DimensionThresholds.CollinearGapMm)]);
        Assert.False(loaded.Values.ContainsKey("Unknown"));
    }

    [Fact]
    public void LoadSkipsRetiredStageFifteenStep()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="CrossMerge"/>
                <Step Name="ExtendAfterMerge" Enabled="false"/>
              </Steps>
              <Debug><Step Name="ExtendAfterMerge" Value="true"/></Debug>
              <Shown><Layer Name="ExtendAfterMerge" Value="true"/></Shown>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps, loaded.Steps);
    }

    [Fact]
    public void LoadMovesSavedPlanExtendIntoRoomBeforePairPass()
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

        DimStep[] expected = DimensionAlgorithmSettings.CanReorderSteps
            ? [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.RoomMerge, DimStep.Offset, DimStep.Extend, DimStep.SmallRoom, DimStep.CrossMerge]
            : [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.Extend, DimStep.SmallRoom, DimStep.CrossMerge];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.True(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
    }

    [Fact]
    public void LoadMovesFormerFirstPlanStepBeforePairPass()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="Weight"/>
                <Step Name="Offset"/>
                <Step Name="RoomMerge"/>
                <Step Name="SmallRoom"/>
                <Step Name="Extend"/>
                <Step Name="Faces"/>
                <Step Name="CrossMerge"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionSettingsCatalog.RoomSteps, loaded.GetStepsInGroup(StageGroup.Room).Select(static state => state.Step));
        Assert.Equal(DimensionSettingsCatalog.PlanSteps, loaded.GetStepsInGroup(StageGroup.Plan).Select(static state => state.Step));
    }

    [Fact]
    public void LoadKeepsCustomRoomExtendOrder()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        DimStepState extend = settings.Steps.Single(static state => state.Step == DimStep.Extend);
        settings.Steps.Remove(extend);
        settings.Steps.Insert(1, extend);

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        IEnumerable<DimStepState> expected = DimensionAlgorithmSettings.CanReorderSteps
            ? settings.Steps
            : DimensionAlgorithmSettings.CreateDefault().Steps;
        Assert.Equal(expected, loaded.Steps);
        DimStep firstRoomStep = DimensionAlgorithmSettings.CanReorderSteps ? DimStep.Extend : DimStep.CornerJoin;
        Assert.Equal(firstRoomStep, loaded.GetStepsInGroup(StageGroup.Room).First().Step);
        Assert.DoesNotContain(loaded.GetStepsInGroup(StageGroup.Plan), static state => state.Step == DimStep.Extend);
    }

    [Fact]
    public void LoadSkipsNumericAndCombinedStepNames()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Steps>
                <Step Name="999" Enabled="false"/>
                <Step Name="0"/>
                <Step Name="Analysis, Contour"/>
                <Step Name="Winner" Enabled="false"/>
              </Steps>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step), loaded.Steps.Select(static state => state.Step));
        Assert.DoesNotContain(loaded.Steps, static state => state.Step == DimStep.DupRef);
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

        IEnumerable<DimStepState> expected = DimensionAlgorithmSettings.CanReorderSteps
            ? settings.Steps
            : DimensionAlgorithmSettings.CreateDefault().Steps;
        Assert.Equal(expected, loaded.Steps);
    }

    [Fact]
    public void LoadKeepsSavedOppositeBeforeCrossMerge()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        int cross = settings.Steps.FindIndex(static state => state.Step == DimStep.CrossMerge);
        settings.Steps.Reverse(cross - 1, 2);

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(DimensionAlgorithmSettings.CreateDefault().Steps, loaded.Steps);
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
        object boxed = DimensionAlgorithmSettings.ConvertThresholdValue(typeof(int), 2.6);

        Assert.IsType<int>(boxed);
        Assert.Equal(3, boxed);
        Assert.IsType<double>(DimensionAlgorithmSettings.ConvertThresholdValue(typeof(double), 2.6));
    }
}
