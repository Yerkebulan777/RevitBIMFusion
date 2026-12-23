using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using TestSupport;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashWallGroupsTests
{
    [Fact]
    public void RefreshCommandTracksApplicableReportAndScanState()
    {
        int requests = 0;
        var vm = new ClashWallGroupsViewModel(new ClashWallGroupSettings(), null, null,
            () => requests++, _ => { }, () => { });
        var command = vm.RefreshFromModelCommand;
        var enabledStates = new List<bool>();
        command.CanExecuteChanged += (_, _) => enabledStates.Add(command.CanExecute(null));

        Assert.False(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(0, requests);

        var counts = new Dictionary<(ClashHostKind, string), int>();
        vm.UpdateFromScan(null, counts, false);
        Assert.True(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(1, requests);
        Assert.False(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(1, requests);

        vm.UpdateFromScan(null, counts, false);
        Assert.True(command.CanExecute(null));
        vm.UpdateFromScan(null, null, false);
        Assert.False(command.CanExecute(null));
        command.Execute(null);
        Assert.Equal(1, requests);

        Assert.Equal([true, false, true, false], enabledStates);
    }

    [Fact]
    public void NewRuleStaysEditableIfReportIsUnloadedBeforeSaving()
    {
        var scan = ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "ПМ-1")]);
        var counts = new Dictionary<(ClashHostKind, string), int> { [(ClashHostKind.Wall, "ПМ")] = 1 };
        var vm = new ClashWallGroupsViewModel(new ClashWallGroupSettings(), scan, counts, () => { }, _ => { }, () => { });
        Assert.Single(vm.Rows).SetCutCommand.Execute(null);
        vm.UpdateFromScan(null, null, false);
        Assert.True(Assert.Single(vm.Rows).IsCut);
        vm.Rows[0].SetManualCommand.Execute(null);
        vm.UpdateFromScan(scan, counts, false);
        Assert.True(Assert.Single(vm.Rows).IsManual);
    }

    [Fact]
    public void ScanProgressPreservesRowsAndOverridesRecountClashesByHostKind()
    {
        var scan = ClashWallScanSnapshot.Build("Model", [(1, ClashHostKind.Wall, "ПМ-1"), (2, ClashHostKind.Floor, "ПМ-2")]);
        var counts = new Dictionary<(ClashHostKind, string), int>
        {
            [(ClashHostKind.Wall, "ПМ")] = 3,
            [(ClashHostKind.Floor, "ПМ")] = 7,
        };
        var vm = new ClashWallGroupsViewModel(new ClashWallGroupSettings(), scan, counts, () => { }, _ => { }, () => { });
        var rows = vm.Rows;
        vm.UpdateFromScan(scan, counts, true);
        vm.UpdateFromScan(scan, counts, false);
        Assert.Same(rows, vm.Rows);
        vm.Rows.Single(row => row.HostKind == ClashHostKind.Floor).SetCutCommand.Execute(null);
        Assert.Contains("Авто — 7", vm.SummaryText);
        Assert.Contains("Вручную — 3", vm.SummaryText);
        vm.UpdateFromScan(scan, new Dictionary<(ClashHostKind, string), int>(), false);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void LargeScanKeepsThreeSortedDistinctMarksAndCountsEveryHost()
    {
        var elements = Enumerable.Range(1, 50000)
            .Select(i => ((long)i, ClashHostKind.Floor, (string?)$"ПМ-{50001 - i:D5}"))
            .Append((50001L, ClashHostKind.Floor, "пм-00001"))
            .Append((50002L, ClashHostKind.Wall, null))
            .Append((50003L, ClashHostKind.Wall, "123"));
        var scan = ClashWallScanSnapshot.Build("Model", elements);
        Assert.Equal(50003, scan.HostById.Count);
        var floors = scan.Prefixes.Single(s => s.HostKind == ClashHostKind.Floor);
        Assert.Equal(50001, scan.HostById.Values.Count(host => host.Kind == ClashHostKind.Floor));
        Assert.Equal(["ПМ-00001", "ПМ-00002", "ПМ-00003"], floors.SampleComments);
        Assert.Equal(2, scan.HostById.Values.Count(host => host.Prefix == ""));
    }

    [Fact]
    public void LegacyGlobalRulesArePreservedWithoutOverridingIndividualPrefixes()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "ClashWallGroups.xml");
        File.WriteAllText(path, """
            <ClashWallGroupSettings>
                <AllWalls>Skip</AllWalls>
                <AllFloors>Cut</AllFloors>
                <Cut><Prefix>ПМ</Prefix></Cut>
                <Floors><Skip><Prefix>ПМ</Prefix></Skip></Floors>
            </ClashWallGroupSettings>
            """);

        var settings = ClashWallGroupSettings.Load(path);
        Assert.Equal(ClashWallGroup.Cut, settings.ClassifyPrefix(ClashHostKind.Wall, "ПМ"));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Floor, "ПМ"));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(ClashHostKind.Floor, "ПК"));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(ClashHostKind.Wall, ""));
        settings.WithPrefixGroup(ClashHostKind.Floor, "ПМ", ClashWallGroup.Manual).Save(path);
        Assert.Equal(ClashWallGroup.Manual, ClashWallGroupSettings.Load(path).ClassifyPrefix(ClashHostKind.Floor, "ПМ"));
        string xml = File.ReadAllText(path);
        Assert.Contains("<AllWalls>Skip</AllWalls>", xml);
        Assert.Contains("<AllFloors>Cut</AllFloors>", xml);
    }

    [Theory]
    [InlineData("СЖМ - 200", "СЖМ")]
    [InlineData("сжм-150", "СЖМ")]
    [InlineData("  CWV-*", "СWV")]
    [InlineData("СWV - 10", "СWV")]
    [InlineData("СIV - 120", "СIV")]
    [InlineData("CIV-120", "СIV")]
    [InlineData("ABCEHKMOPTXY-99", "АВСЕНКМОРТХУ")]
    [InlineData("abcehkmoptxy 12", "АВСЕНКМОРТХУ")]
    [InlineData("120-wall", "")]
    [InlineData("-СЖМ", "")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void PrefixExtractNormalizesLeadingLettersAndLatinHomoglyphs(string? comment, string expected)
    {
        Assert.Equal(expected, ClashWallPrefix.Extract(comment));
    }

    [Fact]
    public void SettingsClassifyPrefixCommentAndSanitizeConflictsToSkip()
    {
        var settings = new ClashWallGroupSettings(
            cutPrefixes: ["сжм", "cwv", ""],
            skipPrefixes: ["CWV", "civ-100"]);

        Assert.Equal(ClashWallGroup.None, settings.ClassifyPrefix(ClashHostKind.Wall, null));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(ClashHostKind.Wall, ""));
        Assert.Equal(ClashWallGroup.Cut, settings.ClassifyPrefix(ClashHostKind.Wall, ClashWallPrefix.Extract("СЖМ - 200")));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Wall, ClashWallPrefix.Extract("cwv-150")));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Wall, ClashWallPrefix.Extract("СIV - 80")));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(ClashHostKind.Wall, ClashWallPrefix.Extract("ГКЛ-75")));
        Assert.Equal(["СЖМ"], settings.CutPrefixes);
        Assert.Equal(["СIV", "СWV"], settings.SkipPrefixes);
    }

    [Theory]
    [InlineData("А", 0)]
    [InlineData("В", 1)]
    [InlineData("Д", 2)]
    public void EditingPrefixPreservesOrdinalOrderAndUnchangedRules(string prefix, int position)
    {
        var original = new ClashWallGroupSettings(["Б", "Г"], floorCutPrefixes: ["ПМ"]);
        var added = original.WithPrefixGroup(ClashHostKind.Wall, prefix, ClashWallGroup.Cut);
        Assert.Equal(prefix, added.CutPrefixes[position]);
        Assert.Equal(["Б", "Г"], original.CutPrefixes);
        Assert.Same(original.FloorCutPrefixes, added.FloorCutPrefixes);
        Assert.Same(added, added.WithPrefixGroup(ClashHostKind.Wall, prefix, ClashWallGroup.Cut));

        var moved = added.WithPrefixGroup(ClashHostKind.Wall, prefix, ClashWallGroup.Skip);
        Assert.Equal(["Б", "Г"], moved.CutPrefixes);
        Assert.Equal([prefix], moved.SkipPrefixes);
        Assert.Equal(ClashWallGroup.Cut, added.ClassifyPrefix(ClashHostKind.Wall, prefix));
    }

    [Fact]
    public void SettingsMovePrefixesAndOverrideEmptyPrefixGroup()
    {
        var settings = new ClashWallGroupSettings()
            .WithPrefixGroup(ClashHostKind.Wall, "CWV-200", ClashWallGroup.Cut)
            .WithPrefixGroup(ClashHostKind.Wall, "сwv - 100", ClashWallGroup.Skip)
            .WithPrefixGroup(ClashHostKind.Wall, "СЖМ", ClashWallGroup.Cut)
            .WithPrefixGroup(ClashHostKind.Wall, "СЖМ", ClashWallGroup.Manual)
            .WithPrefixGroup(ClashHostKind.Wall, "", ClashWallGroup.Skip);

        Assert.Empty(settings.CutPrefixes);
        Assert.Equal(["СWV"], settings.SkipPrefixes);
        Assert.Equal(ClashWallGroup.Skip, settings.EmptyPrefixGroup);
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Wall, ""));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(ClashHostKind.Wall, "СЖМ"));
    }

    [Fact]
    public void SettingsSaveLoadRoundTrip()
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "ClashWallGroups.xml");
        var expected = new ClashWallGroupSettings(["СЖМ", "CWV"], ["civ"], ClashWallGroup.Cut);

        expected.Save(path);
        ClashWallGroupSettings loaded = ClashWallGroupSettings.Load(path);

        Assert.Equal(expected.CutPrefixes, loaded.CutPrefixes);
        Assert.Equal(expected.SkipPrefixes, loaded.SkipPrefixes);
        Assert.Equal(expected.EmptyPrefixGroup, loaded.EmptyPrefixGroup);
        Assert.Equal(ClashWallGroup.Skip, loaded.ClassifyPrefix(ClashHostKind.Wall, ClashWallPrefix.Extract("СIV - 120")));
    }

    [Fact]
    public void SettingsLoadReturnsDefaultsWhenMissingOrMalformed()
    {
        using var temp = new TempDirectory();
        string directory = temp.Create();
        string missingPath = Path.Combine(directory, "missing.xml");
        string badPath = Path.Combine(directory, "bad.xml");
        File.WriteAllText(badPath, "<Broken");

        ClashWallGroupSettings fromMissing = ClashWallGroupSettings.Load(missingPath);
        ClashWallGroupSettings fromBad = ClashWallGroupSettings.Load(badPath);
        Assert.Empty(fromMissing.CutPrefixes);
        Assert.Empty(fromMissing.SkipPrefixes);
        Assert.Equal(ClashWallGroup.Manual, fromMissing.EmptyPrefixGroup);
        Assert.Empty(fromBad.CutPrefixes);
        Assert.Empty(fromBad.SkipPrefixes);
        Assert.Equal(ClashWallGroup.Manual, fromBad.EmptyPrefixGroup);
    }

    [Fact]
    public void SecondWallOfPairGetsGroupRowWithoutSecondCount()
    {
        var counts = new Dictionary<(ClashHostKind Kind, string Prefix), int>();

        ClashWallScanSnapshot.CountClash(counts, (ClashHostKind.Wall, "СЖМ"), (ClashHostKind.Floor, "ПМ"));
        ClashWallScanSnapshot.CountClash(counts, (ClashHostKind.Wall, "СЖМ"), (ClashHostKind.Wall, "СЖМ"));

        Assert.Equal(2, counts[(ClashHostKind.Wall, "СЖМ")]);
        Assert.Equal(0, counts[(ClashHostKind.Floor, "ПМ")]);
    }

    [Fact]
    public void FindHostPairNeedsALocalWallAndAnotherHost()
    {
        ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build("Model",
            [(1, ClashHostKind.Wall, "СЖМ-1"), (2, ClashHostKind.Wall, "ПМ-2"), (3, ClashHostKind.Floor, "ПМ-3"), (4, ClashHostKind.Floor, "ПМ-4")]);
        (string, string, string?) key = ("Model", @"C:\Model.rvt", null);
        ClashElement Local(long id) => new(id, "Model", @"C:\Model.rvt");
        (ClashHostKind, string)? Find(ClashElement first, ClashElement second) => ClashWallScanSnapshot.FindHostPair(
            new ClashIssue("A", "G", ClashStatus.New, "", first, second, null), key, snapshot.HostById);

        Assert.Equal((ClashHostKind.Wall, "ПМ"), Find(Local(1), Local(2)));
        Assert.Equal((ClashHostKind.Floor, "ПМ"), Find(Local(1), Local(3)));
        Assert.Equal((ClashHostKind.Floor, "ПМ"), Find(Local(3), Local(1)));
        Assert.Equal((ClashHostKind.Wall, "СЖМ"), ClashWallScanSnapshot.FindHost(
            new ClashIssue("B", "G", ClashStatus.New, "", Local(3), Local(1), null), key, snapshot.HostById));
        Assert.Null(Find(Local(3), Local(4)));
        Assert.Null(Find(Local(1), new ClashElement(3, "OV", @"C:\OV.rvt")));
        Assert.Null(Find(Local(1), new ClashElement(2, "OV", @"C:\OV.rvt")));
        Assert.Null(Find(Local(1), Local(1)));
    }

    [Fact]
    public void ScanSnapshotAggregatesSamplesAndFindsLocalWallPrefix()
    {
        ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build("Model_AR",
        [
            (10, ClashHostKind.Wall, "СЖМ - 200"),
            (11, ClashHostKind.Wall, "сжм-150"),
            (12, ClashHostKind.Wall, "СЖМ - 250"),
            (13, ClashHostKind.Wall, "СЖМ - 300"),
            (14, ClashHostKind.Wall, "CWV-100"),
            (15, ClashHostKind.Wall, ""),
            (16, ClashHostKind.Wall, "120-brick"),
        ]);

        Assert.Equal(["СWV", "СЖМ", ""], snapshot.Prefixes.Select(item => item.Prefix).ToArray());
        ClashWallPrefixStats szhm = snapshot.Prefixes.Single(item => item.Prefix == "СЖМ");
        Assert.Equal(4, snapshot.HostById.Values.Count(host => host.Prefix == szhm.Prefix));
        Assert.Equal(3, szhm.SampleComments.Length);

        var projectKey = ("Model_AR", @"C:\Model_AR.rvt", (string?)null);
        var localFirst = new ClashIssue("C1", "G", ClashStatus.New, "",
            new ClashElement(10, "Model_AR"), new ClashElement(99, "Model_OV"), null);
        var localSecond = new ClashIssue("C2", "G", ClashStatus.New, "",
            new ClashElement(99, "Model_OV"), new ClashElement(15, "Model_AR"), null);
        var linkedOnly = new ClashIssue("C3", "G", ClashStatus.New, "",
            new ClashElement(10, "Model_OV"), new ClashElement(99, "Model_VK"), null);

        Assert.Equal((ClashHostKind.Wall, "СЖМ"), ClashWallScanSnapshot.FindHost(localFirst, projectKey, snapshot.HostById));
        Assert.Equal((ClashHostKind.Wall, ""), ClashWallScanSnapshot.FindHost(localSecond, projectKey, snapshot.HostById));
        Assert.Null(ClashWallScanSnapshot.FindHost(linkedOnly, projectKey, snapshot.HostById));
        var scope = new ClashWallScanScope([new ClashTest("T", [localFirst, localSecond, linkedOnly, localFirst])], projectKey);
        Assert.True(scope.LocalIds().SetEquals([10L, 15L]));
    }

    [Fact]
    public void WallGroupsViewModelOrdersRowsTogglesAddsAndPreservesUnsavedEdits()
    {
        var initialSettings = new ClashWallGroupSettings(["СЖМ"], ["OLD"]);
        var snapshot = ClashWallScanSnapshot.Build("Model_AR",
        [
            (1, ClashHostKind.Wall, "СЖМ - 200"),
            (2, ClashHostKind.Wall, "CWV - 100"),
            (3, ClashHostKind.Wall, ""),
        ]);
        ClashWallGroupSettings? saved = null;
        var clashCounts = new Dictionary<(ClashHostKind Kind, string Prefix), int>
        {
            [(ClashHostKind.Wall, "СЖМ")] = 4,
            [(ClashHostKind.Wall, "СWV")] = 2,
            [(ClashHostKind.Wall, "")] = 1,
        };

        var vm = new ClashWallGroupsViewModel(
            initialSettings,
            snapshot,
            clashCounts,
            onRefreshFromModel: () => { },
            onSave: settings => saved = settings,
            onCancel: () => { });

        // Saved rules without clashes are hidden but retained on save.
        // Note: Latin 'O' in "OLD" normalizes to Cyrillic 'О'.
        Assert.Equal(["СWV", "", "СЖМ"], vm.Rows.Select(row => row.Prefix).ToArray());
        Assert.True(vm.Rows[0].IsNeedsAttention);
        Assert.Equal(["2", "1", "4"], vm.Rows.Select(row => row.ClashCountText).ToArray());

        // Toggle CWV to Cut and verify summary + save.
        vm.Rows[0].SetCutCommand.Execute(null);
        Assert.Equal(ClashWallGroup.Cut, vm.Rows.Single(row => row.Prefix == "СWV").Group);
        Assert.Contains("Авто — 6", vm.SummaryText);

        // Refreshing from scan preserves unsaved toggle.
        ClashWallScanSnapshot updatedScan = ClashWallScanSnapshot.Build("Model_AR",
        [
            (1, ClashHostKind.Wall, "СЖМ - 200"),
            (2, ClashHostKind.Wall, "CWV - 100"),
            (4, ClashHostKind.Wall, "CIV - 120"),
        ]);
        vm.UpdateFromScan(updatedScan, clashCounts, isScanning: false);
        Assert.Equal(ClashWallGroup.Cut, vm.Rows.Single(row => row.Prefix == "СWV").Group);
        Assert.DoesNotContain(vm.Rows, row => row.Prefix == "СIV");

        vm.SaveCommand.Execute(null);
        Assert.NotNull(saved);
        Assert.Equal(["СWV", "СЖМ"], saved!.CutPrefixes);
        Assert.Equal(["ОLD"], saved.SkipPrefixes);
    }

    [Fact]
    public void SavedOnlyPrefixRemainsVisibleAfterToggleToManualAndRefresh()
    {
        var initialSettings = new ClashWallGroupSettings(cutPrefixes: ["СЖМ"], skipPrefixes: ["OLD"]);
        var snapshot = ClashWallScanSnapshot.Build("Model_AR", [(1, ClashHostKind.Wall, "СЖМ - 200")]);
        ClashWallGroupSettings? saved = null;

        var vm = new ClashWallGroupsViewModel(
            initialSettings,
            snapshot,
            clashCounts: null,
            onRefreshFromModel: () => { },
            onSave: settings => saved = settings,
            onCancel: () => { });

        ClashWallGroupRow oldRow = vm.Rows.Single(row => row.Prefix == "ОLD");
        Assert.False(oldRow.IsInModel);
        oldRow.SetManualCommand.Execute(null);

        vm.UpdateFromScan(snapshot, clashCounts: null, isScanning: false);

        ClashWallGroupRow retained = Assert.Single(vm.Rows, row => row.Prefix == "ОLD");
        Assert.Equal(ClashWallGroup.Manual, retained.Group);

        vm.SaveCommand.Execute(null);
        Assert.NotNull(saved);
        Assert.Empty(saved!.SkipPrefixes);
        Assert.Equal(["СЖМ"], saved.CutPrefixes);
    }

    [Fact]
    public void FloorSettingsClassifyIndependentlyFromWallsAndLoadLegacyXml()
    {
        var settings = new ClashWallGroupSettings(
            cutPrefixes: ["СЖМ"],
            skipPrefixes: ["ПМ"],
            emptyPrefixGroup: ClashWallGroup.Skip,
            floorCutPrefixes: ["пм", "монолит"],
            floorSkipPrefixes: ["сжм"],
            floorEmptyPrefixGroup: ClashWallGroup.Cut);

        Assert.Equal(ClashWallGroup.None, settings.ClassifyPrefix(ClashHostKind.None, "СЖМ"));
        Assert.Equal(ClashWallGroup.Cut, settings.ClassifyPrefix(ClashHostKind.Wall, "СЖМ"));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Floor, "СЖМ"));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Wall, "ПМ"));
        Assert.Equal(ClashWallGroup.Cut, settings.ClassifyPrefix(ClashHostKind.Floor, "ПМ"));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashHostKind.Wall, ""));
        Assert.Equal(ClashWallGroup.Cut, settings.ClassifyPrefix(ClashHostKind.Floor, ""));

        ClashWallGroupSettings toggled = settings.WithPrefixGroup(ClashHostKind.Floor, "СЖМ", ClashWallGroup.Cut);
        Assert.Equal(ClashWallGroup.Cut, toggled.ClassifyPrefix(ClashHostKind.Wall, "СЖМ"));
        Assert.Equal(ClashWallGroup.Cut, toggled.ClassifyPrefix(ClashHostKind.Floor, "СЖМ"));

        using var temp = new TempDirectory();
        string directory = temp.Create();
        string roundTripPath = Path.Combine(directory, "both.xml");
        settings.Save(roundTripPath);
        ClashWallGroupSettings loaded = ClashWallGroupSettings.Load(roundTripPath);
        Assert.Equal(settings.FloorCutPrefixes, loaded.FloorCutPrefixes);
        Assert.Equal(settings.FloorSkipPrefixes, loaded.FloorSkipPrefixes);
        Assert.Equal(settings.FloorEmptyPrefixGroup, loaded.FloorEmptyPrefixGroup);
        Assert.Equal(settings.CutPrefixes, loaded.CutPrefixes);
        Assert.Equal(settings.EmptyPrefixGroup, loaded.EmptyPrefixGroup);

        string legacyPath = Path.Combine(directory, "legacy.xml");
        File.WriteAllText(
            legacyPath,
            """
            <?xml version="1.0" encoding="utf-8"?>
            <ClashWallGroupSettings>
              <Cut><Prefix>СЖМ</Prefix></Cut>
              <Skip><Prefix>СWV</Prefix></Skip>
              <EmptyPrefixGroup>Skip</EmptyPrefixGroup>
            </ClashWallGroupSettings>
            """);
        ClashWallGroupSettings legacy = ClashWallGroupSettings.Load(legacyPath);
        Assert.Equal(["СЖМ"], legacy.CutPrefixes);
        Assert.Equal(["СWV"], legacy.SkipPrefixes);
        Assert.Equal(ClashWallGroup.Skip, legacy.EmptyPrefixGroup);
        Assert.Empty(legacy.FloorCutPrefixes);
        Assert.Empty(legacy.FloorSkipPrefixes);
        Assert.Equal(ClashWallGroup.Manual, legacy.FloorEmptyPrefixGroup);
    }

    [Fact]
    public void ScanSnapshotAndViewModelHandleMixedWallsAndFloorsIndependently()
    {
        ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build("Model_KR",
        [
            (10, ClashHostKind.Wall, "ПМ-200"),
            (20, ClashHostKind.Floor, "ПМ-220"),
            (21, ClashHostKind.Floor, "ПМ-180"),
            (30, ClashHostKind.None, "IGNORED"),
        ]);

        Assert.Equal(2, snapshot.Prefixes.Length);
        Assert.Equal(ClashHostKind.Wall, snapshot.Prefixes[0].HostKind);
        Assert.Single(snapshot.HostById.Values, host => host.Kind == ClashHostKind.Wall);
        Assert.Equal(ClashHostKind.Floor, snapshot.Prefixes[1].HostKind);
        Assert.Equal(2, snapshot.HostById.Values.Count(host => host.Kind == ClashHostKind.Floor));

        var projectKey = ("Model_KR", @"C:\Model_KR.rvt", (string?)null);
        var floorIssue = new ClashIssue("F1", "G", ClashStatus.New, "",
            new ClashElement(20, "Model_KR"), new ClashElement(99, "Model_OV"), null);
        Assert.Equal((ClashHostKind.Floor, "ПМ"), ClashWallScanSnapshot.FindHost(floorIssue, projectKey, snapshot.HostById));

        ClashWallGroupSettings? saved = null;
        var vm = new ClashWallGroupsViewModel(
            new ClashWallGroupSettings(cutPrefixes: ["ПМ"], floorSkipPrefixes: ["ПМ"]),
            snapshot,
            clashCounts: null,
            onRefreshFromModel: () => { },
            onSave: settings => saved = settings,
            onCancel: () => { });

        ClashWallGroupRow wallRow = vm.Rows.Single(row => row.HostKind == ClashHostKind.Wall && row.Prefix == "ПМ");
        ClashWallGroupRow floorRow = vm.Rows.Single(row => row.HostKind == ClashHostKind.Floor && row.Prefix == "ПМ");
        Assert.Equal("Стена", wallRow.HostKindLabel);
        Assert.Equal("Перекрытие", floorRow.HostKindLabel);
        Assert.Equal(ClashWallGroup.Cut, wallRow.Group);
        Assert.Equal(ClashWallGroup.Skip, floorRow.Group);
        Assert.Contains("нет отчёта", vm.SummaryText);
        Assert.Equal("–", floorRow.ClashCountText);

        floorRow.SetCutCommand.Execute(null);
        Assert.Contains("нет отчёта", vm.SummaryText);

        vm.SaveCommand.Execute(null);
        Assert.NotNull(saved);
        Assert.Equal(["ПМ"], saved!.CutPrefixes);
        Assert.Equal(["ПМ"], saved.FloorCutPrefixes);
        Assert.Empty(saved.FloorSkipPrefixes);
    }
}
