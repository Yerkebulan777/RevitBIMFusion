using AutoDimensionModule.Core;
using System.Reflection;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class DimensionAlgorithmSettingsTests : IDisposable
{
    [Fact]
    public void DefaultFilePathIsInDocumentsSettingsDirectory()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string expected = Path.Combine(documents, "RevitBIMFusion", "Settings", "AutoDimensionAlgorithm.xml");

        Assert.Equal(expected, DimensionAlgorithmSettings.FilePath);
    }

    [Fact]
    public void DisabledCrossMergeClearsDebugWhileLineSelectionKeepsTheMergedStageDebug()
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
        Assert.False(settings.IsExecutionOptionEnabled(DimStep.SmallRoom));
        Assert.True(settings.DebugEnabled[DimStep.SmallRoom]);
        Assert.True(settings.Shown[DimStep.SmallRoom]);
        settings.DebugEnabled[DimStep.CrossMerge] = true;
        settings.Shown[DimStep.CrossMerge] = true;
        Assert.True(settings.TrySave(path));
        Assert.False(settings.DebugEnabled[DimStep.CrossMerge]);
        string saved = File.ReadAllText(path);
        Assert.Contains("<DupRef Enabled=\"false\"", saved);
        Assert.True(DimensionAlgorithmSettings.Load(path).DebugEnabled[DimStep.SmallRoom]);
        settings.LineSelectionEnabled = true;
        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings enabled = DimensionAlgorithmSettings.Load(path);
        Assert.True(enabled.IsExecutionOptionEnabled(DimStep.SmallRoom));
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
        string path = Path.Combine(_temp.Create(), "disabled.xml");
        File.WriteAllText(path, "<AutoDimensionAlgorithm><Steps><Step Name=\"CrossMerge\" Enabled=\"false\"/></Steps></AutoDimensionAlgorithm>");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        foreach (DimStep step in settings.Shown.Keys.ToArray())
        {
            settings.Shown[step] = step == DimStep.Creation;
        }

        settings.DebugEnabled[DimStep.Dimensions] = true;
        settings.DebugEnabled[DimStep.Creation] = true;
        settings.PlanningEnabled = true;

        Assert.Equal("Settings: disabled 11; debug 12,14; visible 14. Stage 09 room pairs and Id hand-off on, face duplicate selection on.", settings.DescribeSettings());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void SummaryReportsBothOperationsOfMergedStage09(bool roomsEnabled, bool selectionEnabled)
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.RoomsEnabled = roomsEnabled;
        settings.LineSelectionEnabled = selectionEnabled;

        Assert.Equal(roomsEnabled || selectionEnabled, settings.IsEnabled(DimStep.SmallRoom));
        Assert.Equal(selectionEnabled, settings.IsExecutionOptionEnabled(DimStep.SmallRoom));
        string summary = settings.DescribeSettings();
        string[] disabled = summary.Split(';')[0]["Settings: disabled ".Length..].Split(',');
        Assert.Equal(!roomsEnabled && !selectionEnabled, disabled.Contains("09"));
        Assert.Contains($"Stage 09 room pairs and Id hand-off {(roomsEnabled ? "on" : "off")}, face duplicate selection {(selectionEnabled ? "on" : "off")}.", summary);
    }

    [Fact]
    public void DimensionsStageCanBeDisabledAndPersistedToXml()
    {
        string path = Path.Combine(_temp.Create(), "dimensions.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        Assert.True(settings.IsEnabled(DimStep.Dimensions));
        Assert.True(settings.ReferenceDeduplicationEnabled);

        settings.SetOptionalStageEnabled(DimStep.Dimensions, false);
        Assert.False(settings.IsEnabled(DimStep.Dimensions));
        Assert.False(settings.ReferenceDeduplicationEnabled);
        Assert.Contains("disabled 12", settings.DescribeSettings());

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.False(loaded.IsEnabled(DimStep.Dimensions));
        Assert.False(loaded.ReferenceDeduplicationEnabled);

        loaded.SetOptionalStageEnabled(DimStep.Dimensions, true);
        loaded.DebugEnabled[DimStep.Dimensions] = true;
        loaded.Shown[DimStep.Dimensions] = true;
        Assert.True(loaded.IsEnabled(DimStep.Dimensions));
        Assert.Contains("debug 12", loaded.DescribeSettings());
        Assert.Contains("visible 12", loaded.DescribeSettings());
        Assert.True(loaded.TrySave(path));

        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.IsEnabled(DimStep.Dimensions));
        Assert.True(reloaded.DebugEnabled[DimStep.Dimensions]);
        Assert.True(reloaded.Shown[DimStep.Dimensions]);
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
    [InlineData("SmallRoom", "DupRef")]
    [InlineData("DupRef", "SmallRoom")]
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

        Assert.True(loaded.DebugEnabled[DimStep.SmallRoom]);
        Assert.True(loaded.Shown[DimStep.SmallRoom]);
        Assert.True(loaded.TrySave(path));
        Assert.DoesNotContain("Winner", File.ReadAllText(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DebugEnabled[DimStep.SmallRoom]);
        Assert.True(reloaded.Shown[DimStep.SmallRoom]);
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
        Assert.Equal(1500, loaded.Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
        Assert.False(loaded.DebugEnabled[DimStep.CrossMerge]);
        Assert.False(loaded.Shown[DimStep.CrossMerge]);
        Assert.True(loaded.TrySave(path));
        Assert.DoesNotContain("LongMerge", File.ReadAllText(path));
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
                <Threshold Name="MergeResultMinScore" Value="2"/>
                <Threshold Name="BrickworkMergePerpMm" Value="4000"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);
        DimensionAlgorithmSettings migrated = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(1, migrated.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
        Assert.False(migrated.Values.ContainsKey("MergeMinScore"));
        Assert.False(migrated.Values.ContainsKey("MergeResultMinScore"));
        Assert.Equal(1500, migrated.Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
        migrated.Values[nameof(DimensionThresholds.MergeLineMinScore)] = 2.5;
        Assert.True(migrated.TrySave(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(2.5, reloaded.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
        Assert.False(reloaded.Values.ContainsKey("MergeMinScore"));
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
        Assert.Equal(1, migrated.Values[nameof(DimensionThresholds.MergePairMinScore)]);
        Assert.Equal(1500, migrated.Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
        Assert.Equal("Custom H", migrated.HorizontalTypeName);
        Assert.Equal("Custom V", migrated.VerticalTypeName);
        Assert.True(migrated.TrySave(path));
        Assert.Equal(1, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergePairMinScore)]);
        migrated.Values[nameof(DimensionThresholds.MergePairMinScore)] = 2.5;
        Assert.True(migrated.TrySave(path));
        Assert.Equal(2.5, DimensionAlgorithmSettings.Load(path).Values[nameof(DimensionThresholds.MergePairMinScore)]);
    }

    [Fact]
    public void LegacyWeightMergeThresholdsMigrateToMergeMaxPerpMm()
    {
        string path = Path.Combine(_temp.Create(), "legacy-merge-weights.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm MergeThresholdVersion="1">
              <Thresholds>
                <Threshold Name="InsulationMergePerpMm" Value="1500"/>
                <Threshold Name="RoomHoleMergePerpMm" Value="2000"/>
                <Threshold Name="BrickworkMergePerpMm" Value="2500"/>
                <Threshold Name="AuxiliaryMergePerpMm" Value="3500"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(3500, loaded.Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
        Assert.False(loaded.Values.ContainsKey("InsulationMergePerpMm"));
        Assert.False(loaded.Values.ContainsKey("RoomHoleMergePerpMm"));
        Assert.False(loaded.Values.ContainsKey("BrickworkMergePerpMm"));
        Assert.False(loaded.Values.ContainsKey("AuxiliaryMergePerpMm"));

        Assert.True(loaded.TrySave(path));
        string saved = File.ReadAllText(path);
        Assert.Contains("MergeMaxPerpMm", saved);
        Assert.DoesNotContain("AuxiliaryMergePerpMm", saved);
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(3500, reloaded.Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
    }

    [Fact]
    public void LegacyWeightMergeThresholdsIgnoreInvalidNegativeAndNonFiniteValues()
    {
        string negativeOnly = Path.Combine(_temp.Create(), "legacy-negative.xml");
        File.WriteAllText(negativeOnly, """
            <AutoDimensionAlgorithm MergeThresholdVersion="1">
              <Thresholds>
                <Threshold Name="BrickworkMergePerpMm" Value="-100"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        Assert.Equal(1500, DimensionAlgorithmSettings.Load(negativeOnly).Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);

        string mixedValidAndInvalid = Path.Combine(_temp.Create(), "legacy-mixed-invalid.xml");
        File.WriteAllText(mixedValidAndInvalid, """
            <AutoDimensionAlgorithm MergeThresholdVersion="1">
              <Thresholds>
                <Threshold Name="MergeMaxPerpMm" Value="not-a-number"/>
                <Threshold Name="BrickworkMergePerpMm" Value="4000"/>
                <Threshold Name="AuxiliaryMergePerpMm" Value="NaN"/>
                <Threshold Name="InsulationMergePerpMm" Value="Infinity"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        Assert.Equal(4000, DimensionAlgorithmSettings.Load(mixedValidAndInvalid).Values[nameof(DimensionThresholds.MergeMaxPerpMm)]);
    }
    [Fact]
    public void LegacyCapValuesClampToNewMaximumInsteadOfResettingToDefault()
    {
        string path = Path.Combine(_temp.Create(), "legacy-caps.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm ScoreVersion="2">
              <Thresholds>
                <Threshold Name="MergeMinScore" Value="17.5"/>
                <Threshold Name="MergeLineMinScore" Value="4.5"/>
                <Threshold Name="MergePairMinScore" Value="12.5"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.False(loaded.Values.ContainsKey("MergeMinScore"));
        Assert.Equal(3, loaded.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
        Assert.Equal(3, loaded.Values[nameof(DimensionThresholds.MergePairMinScore)]);
    }

    [Fact]
    public void MinimumSavedUnderPreviousScoreVersionResetsToDefault()
    {
        string path = Path.Combine(_temp.Create(), "old-pair-version.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm ScoreVersion="0">
              <Thresholds>
                <Threshold Name="MergePairMinScore" Value="7"/>
                <Threshold Name="WallBetweenMaxMm" Value="1500"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(DimensionAlgorithmSettings.GetDefaultValue(nameof(DimensionThresholds.MergePairMinScore)), loaded.Values[nameof(DimensionThresholds.MergePairMinScore)]);
        Assert.False(loaded.Values.ContainsKey("WallBetweenMaxMm"));
    }

    [Fact]
    public void ValuesAboveLegacyCapStillFallBackToDefault()
    {
        string path = Path.Combine(_temp.Create(), "above-legacy.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm ScoreVersion="1">
              <Thresholds>
                <Threshold Name="MergeMinScore" Value="18.5"/>
                <Threshold Name="MergeLineMinScore" Value="5.5"/>
                <Threshold Name="MergePairMinScore" Value="13.5"/>
              </Thresholds>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.False(loaded.Values.ContainsKey("MergeMinScore"));
        Assert.Equal(DimensionAlgorithmSettings.GetDefaultValue(nameof(DimensionThresholds.MergeLineMinScore)), loaded.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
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
        DimStep[] expected = [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.SmallRoom, DimStep.Extend, DimStep.CrossMerge];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.Equal(expected[1..^2], loaded.GetStepsInGroup(StageGroup.Room).Select(static state => state.Step));
        Assert.True(loaded.IsEnabled(DimStep.Faces));
        Assert.False(loaded.IsEnabled(DimStep.CrossMerge));
        Assert.True(loaded.TrySave(path));
        Assert.Equal(loaded.Steps, DimensionAlgorithmSettings.Load(path).Steps);
    }

    [Fact]
    public void DefaultOrderExtendsEndsBeforeCrossMerge()
    {
        DimStep[] steps = [.. DimensionAlgorithmSettings.CreateDefault().Steps.Select(static state => state.Step)];

        Assert.Equal(Array.IndexOf(steps, DimStep.RoomMerge) + 1, Array.IndexOf(steps, DimStep.SmallRoom));
        Assert.Equal(DimStep.Faces, steps[0]);
        Assert.Equal(Array.IndexOf(steps, DimStep.SmallRoom) + 1, Array.IndexOf(steps, DimStep.Extend));
        Assert.Equal(Array.IndexOf(steps, DimStep.Extend) + 1, Array.IndexOf(steps, DimStep.CrossMerge));
    }

    [Fact]
    public void LegacyFacesUseFixedOrderAndKeepFlags()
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
        Assert.Equal(DimStep.CornerJoin, loaded.Steps[1].Step);
        Assert.Equal(DimStep.Weight, loaded.Steps[2].Step);
        Assert.True(loaded.Steps[1].Enabled);
        Assert.Equal(new DimStepState(DimStep.CrossMerge, false), loaded.Steps.Single(static state => state.Step == DimStep.CrossMerge));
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
    public void SaveThenLoadRoundtripsEnabledAndValues()
    {
        string path = Path.Combine(_temp.Create(), "AutoDimensionAlgorithm.xml");
        File.WriteAllText(path, "<AutoDimensionAlgorithm><Steps><Step Name=\"CrossMerge\" Enabled=\"false\"/></Steps></AutoDimensionAlgorithm>");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        settings.Values[nameof(DimensionThresholds.CollinearGapMm)] = 750.5;
        settings.Values[nameof(DimensionThresholds.PerimeterFacadeMaxWythes)] = 3;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(settings.Steps, loaded.Steps);
        Assert.Equal(settings.Values, loaded.Values);
    }

    [Theory]
    [InlineData("CrossMerge")]
    [InlineData("Extend")]
    [InlineData("SmallRoom")]
    [InlineData("Dimensions")]
    [InlineData("Planning")]
    public void OptionalStageCanBeReenabledWithoutResettingOtherSettings(string name)
    {
        DimStep step = Enum.Parse<DimStep>(name);
        string path = Path.Combine(_temp.Create(), "optional.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.Values[nameof(DimensionThresholds.CollinearGapMm)] = 750.5;
        settings.PerimeterEnabled = false;
        settings.SetOptionalStageEnabled(step, false);
        Assert.True(settings.TrySave(path));

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.False(loaded.IsExecutionOptionEnabled(step));
        loaded.SetOptionalStageEnabled(step, true);
        Assert.True(loaded.TrySave(path));

        DimensionAlgorithmSettings restored = DimensionAlgorithmSettings.Load(path);
        Assert.True(restored.IsExecutionOptionEnabled(step));
        Assert.False(restored.PerimeterEnabled);
        Assert.Equal(750.5, restored.Values[nameof(DimensionThresholds.CollinearGapMm)]);
    }

    [Fact]
    public void PlanningIsOnByDefaultAndRoundTrips()
    {
        string path = Path.Combine(_temp.Create(), "planning.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.True(settings.PlanningEnabled);

        settings.PlanningEnabled = true;
        Assert.True(settings.TrySave(path));
        Assert.True(DimensionAlgorithmSettings.Load(path).PlanningEnabled);

        settings.PlanningEnabled = false;
        Assert.True(settings.TrySave(path));
        Assert.Contains("Enabled=\"false\"", File.ReadAllText(path));
        Assert.False(DimensionAlgorithmSettings.Load(path).PlanningEnabled);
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

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void LegacyCreationAndTextDebugMergeRegardlessOfOrder(bool creation, bool text, bool expected)
    {
        foreach (bool reverse in new[] { false, true })
        {
            string path = Path.Combine(_temp.Create(), "legacy-merge.xml");
            string creationStep = $"<Step Name=\"Creation\" Value=\"{creation}\"/>";
            string textStep = $"<Step Name=\"Text\" Value=\"{text}\"/>";
            string steps = reverse ? textStep + creationStep : creationStep + textStep;
            string xml = $"<AutoDimensionAlgorithm><Debug>{steps}</Debug><Shown><Layer Name=\"Text\" Value=\"true\"/></Shown></AutoDimensionAlgorithm>";
            File.WriteAllText(path, xml);

            DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
            Assert.Equal(expected, loaded.DebugEnabled[DimStep.Creation]);
            Assert.Equal(expected, loaded.Shown[DimStep.Creation]);
            Assert.True(loaded.TrySave(path));
            Assert.DoesNotContain("Name=\"Text\"", File.ReadAllText(path));
            DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
            Assert.Equal(expected, reloaded.DebugEnabled[DimStep.Creation]);
            Assert.Equal(expected, reloaded.Shown[DimStep.Creation]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Shown><Layer Name=\"Text\" Value=\"false\"/></Shown>")]
    public void LegacyHiddenTextStaysHiddenAndOtherSettingsSurvive(string shown)
    {
        string path = Path.Combine(_temp.Create(), "legacy-hidden.xml");
        string xml = $"""
            <AutoDimensionAlgorithm>
              <Groups Perimeter="false" Rooms="true" Dimensions="true"/>
              <Thresholds><Threshold Name="PerimeterOffsetMm" Value="750.5"/></Thresholds>
              <Debug><Step Name="Creation" Value="true"/></Debug>
              {shown}
            </AutoDimensionAlgorithm>
            """;
        File.WriteAllText(path, xml);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(loaded.DebugEnabled[DimStep.Creation]);
        Assert.False(loaded.Shown[DimStep.Creation]);
        Assert.False(loaded.PerimeterEnabled);
        Assert.Equal(750.5, loaded.Values[nameof(DimensionThresholds.PerimeterOffsetMm)]);
        Assert.True(loaded.TrySave(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.DebugEnabled[DimStep.Creation]);
        Assert.False(reloaded.Shown[DimStep.Creation]);
        Assert.False(reloaded.PerimeterEnabled);
        Assert.Equal(750.5, reloaded.Values[nameof(DimensionThresholds.PerimeterOffsetMm)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LegacyStageLayerVisibilityRequiresDebug(bool debug)
    {
        string path = Path.Combine(_temp.Create(), "legacy.xml");
        string debugXml = debug ? "<Debug><Step Name=\"Dimensions\" Value=\"true\"/></Debug>" : string.Empty;
        File.WriteAllText(path, "<AutoDimensionAlgorithm>" + debugXml +
            "<Shown><Layer Name=\"Dimensions\" Value=\"true\"/></Shown>" +
            "<DimensionsCategory Value=\"true\"/></AutoDimensionAlgorithm>");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(debug, settings.Shown[DimStep.Dimensions]);
        Assert.True(settings.TrySave(path));
        Assert.DoesNotContain("DimensionsCategory", File.ReadAllText(path));
        Assert.Equal(debug, DimensionAlgorithmSettings.Load(path).Shown[DimStep.Dimensions]);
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
        settings.Shown[DimStep.Creation] = false;
        settings.Shown[DimStep.Finish] = true;
        settings.DebugEnabled[DimStep.Contour] = true;
        settings.DebugEnabled[DimStep.Weight] = true;
        settings.DebugEnabled[DimStep.Finish] = true;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);

        Assert.True(loaded.Shown[DimStep.Contour]);
        Assert.True(loaded.Shown[DimStep.Finish]);
        Assert.False(loaded.Shown[DimStep.Weight]);
        Assert.False(loaded.Shown[DimStep.Dimensions]);
        Assert.False(loaded.Shown[DimStep.Creation]);
        Assert.Equal(settings.DebugEnabled, loaded.DebugEnabled);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Theory]
    [InlineData((int)DimStep.Faces, false)]
    [InlineData((int)DimStep.Creation, true)]
    [InlineData((int)DimStep.SmallRoom, true)]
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
    public void LegacyRoomCategoryIsIgnoredWhileOtherSettingsSurvive()
    {
        string path = Path.Combine(_temp.Create(), "legacy-room.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm>
              <Debug><Step Name="Finish" Value="true"/></Debug>
              <Shown><RoomCategory Value="true"/><Layer Name="Finish" Value="true"/></Shown>
              <DimensionsCategory Value="true"/>
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(path);
        Assert.True(settings.DebugEnabled[DimStep.Finish]);
        Assert.True(settings.Shown[DimStep.Finish]);
        Assert.True(settings.TrySave(path));
        Assert.DoesNotContain("RoomCategory", File.ReadAllText(path));
        Assert.DoesNotContain("DimensionsCategory", File.ReadAllText(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);
        Assert.True(reloaded.Shown[DimStep.Finish]);
    }

    [Fact]
    public void LayerShownTreatsNullAsAllVisibleAndMissingKeyAsHidden()
    {
        Assert.True(DimensionAlgorithmSettings.IsLayerShown(null, DimStep.SmallRoom));

        var shown = new Dictionary<DimStep, bool> { [DimStep.SmallRoom] = true };
        Assert.True(DimensionAlgorithmSettings.IsLayerShown(shown, DimStep.SmallRoom));
        Assert.False(DimensionAlgorithmSettings.IsLayerShown(shown, DimStep.Weight));

        shown[DimStep.SmallRoom] = false;
        Assert.False(DimensionAlgorithmSettings.IsLayerShown(shown, DimStep.SmallRoom));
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

        DimStep[] expected = [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.SmallRoom, DimStep.Extend, DimStep.CrossMerge];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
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
    public void LoadKeepsSavedExtendFlagBeforeCrossMerge()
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

        DimStep[] expected = [DimStep.Faces, DimStep.CornerJoin, DimStep.Weight, DimStep.Offset, DimStep.RoomMerge, DimStep.SmallRoom, DimStep.Extend, DimStep.CrossMerge];
        Assert.Equal(expected, loaded.Steps.Select(static state => state.Step));
        Assert.False(loaded.Steps.Single(static state => state.Step == DimStep.Extend).Enabled);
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
    public void SavedOrderIsIgnoredAndDisabledStageSurvivesResave()
    {
        string path = Path.Combine(_temp.Create(), "order.xml");
        File.WriteAllText(path, """
            <AutoDimensionAlgorithm><Steps>
              <Step Name="CrossMerge" Enabled="false"/>
              <Step Name="Extend" Scope="Room"/>
              <Step Name="Offset"/>
              <Step Name="Weight"/>
            </Steps></AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings loaded = DimensionAlgorithmSettings.Load(path);
        Assert.Equal(DimensionSettingsCatalog.RoomSteps, loaded.GetStepsInGroup(StageGroup.Room).Select(static state => state.Step));
        Assert.False(loaded.IsEnabled(DimStep.CrossMerge));
        Assert.True(loaded.TrySave(path));
        Assert.False(DimensionAlgorithmSettings.Load(path).IsEnabled(DimStep.CrossMerge));
        string saved = File.ReadAllText(path);
        Assert.DoesNotContain("Name=\"Extend\"", saved);
        Assert.Contains("Name=\"CrossMerge\"", saved);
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

    [Theory]
    [InlineData(nameof(DimensionThresholds.MergeLineMinScore), "0", true, 0)]
    [InlineData(nameof(DimensionThresholds.MergeLineMinScore), "3", true, 3)]
    [InlineData(nameof(DimensionThresholds.MergeLineMinScore), "3.1", false, 0)]
    [InlineData(nameof(DimensionThresholds.MergeLineMinScore), "4", false, 0)]
    [InlineData(nameof(DimensionThresholds.MergeLineMinScore), "-0.1", false, 0)]
    [InlineData(nameof(DimensionThresholds.MergePairMinScore), "0", true, 0)]
    [InlineData(nameof(DimensionThresholds.MergePairMinScore), "3", true, 3)]
    [InlineData(nameof(DimensionThresholds.MergePairMinScore), "3.1", false, 0)]
    [InlineData(nameof(DimensionThresholds.MergePairMinScore), "4", false, 0)]
    [InlineData(nameof(DimensionThresholds.MergePairMinScore), "-0.1", false, 0)]
    public void MergeMinScoreTryParseEnforcesZeroToThreeRange(string name, string text, bool expected, double value)
    {
        ThresholdInfo info = DimensionSettingsCatalog.Items.Single(item => item.Name == name);

        bool parsed = info.TryParse(text, out double actual);

        Assert.Equal(expected, parsed);
        if (expected)
        {
            Assert.Equal(value, actual);
        }
    }

    [Fact]
    public void MergeMinScoresZeroValuePersistsAcrossSaveAndLoad()
    {
        string path = Path.Combine(_temp.Create(), "merge-zero.xml");
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.CreateDefault();
        settings.Values[nameof(DimensionThresholds.MergeLineMinScore)] = 0;
        settings.Values[nameof(DimensionThresholds.MergePairMinScore)] = 0;

        Assert.True(settings.TrySave(path));
        DimensionAlgorithmSettings reloaded = DimensionAlgorithmSettings.Load(path);

        Assert.Equal(0, reloaded.Values[nameof(DimensionThresholds.MergeLineMinScore)]);
        Assert.Equal(0, reloaded.Values[nameof(DimensionThresholds.MergePairMinScore)]);
    }

    [Fact]
    public void IntThresholdIsBoxedAsInt32()
    {
        object boxed = DimensionAlgorithmSettings.ConvertThresholdValue(typeof(int), 2.6);

        Assert.IsType<int>(boxed);
        Assert.Equal(3, boxed);
        Assert.IsType<double>(DimensionAlgorithmSettings.ConvertThresholdValue(typeof(double), 2.6));
    }

    [Fact]
    public void LoadResetsLegacyMergeWallAxisMinMmWithoutWallAxisVersion()
    {
        string legacyPath = Path.Combine(_temp.Create(), "legacy-wall-axis.xml");
        File.WriteAllText(legacyPath, """
            <AutoDimensionAlgorithm ScoreVersion="1" MergeThresholdVersion="1">
              <Threshold Name="MergeWallAxisMinMm" Value="500" />
              <Threshold Name="MergeWallAxisHardMinMm" Value="300" />
            </AutoDimensionAlgorithm>
            """);

        DimensionAlgorithmSettings legacy = DimensionAlgorithmSettings.Load(legacyPath);
        Assert.Equal(300.0, legacy.Values[nameof(DimensionThresholds.MergeWallAxisMinMm)]);

        legacy.Values[nameof(DimensionThresholds.MergeWallAxisMinMm)] = 350.0;
        string currentPath = Path.Combine(_temp.Create(), "current-wall-axis.xml");
        Assert.True(legacy.TrySave(currentPath));
        DimensionAlgorithmSettings current = DimensionAlgorithmSettings.Load(currentPath);
        Assert.Equal(350.0, current.Values[nameof(DimensionThresholds.MergeWallAxisMinMm)]);
    }
}
