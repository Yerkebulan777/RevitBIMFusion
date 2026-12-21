using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using TestSupport;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashWallGroupsTests
{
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

        Assert.Equal(ClashWallGroup.None, settings.ClassifyPrefix(null));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(""));
        Assert.Equal(ClashWallGroup.Cut, settings.ClassifyPrefix(ClashWallPrefix.Extract("СЖМ - 200")));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashWallPrefix.Extract("cwv-150")));
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(ClashWallPrefix.Extract("СIV - 80")));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix(ClashWallPrefix.Extract("ГКЛ-75")));
        Assert.Equal(["СЖМ"], settings.CutPrefixes);
        Assert.Equal(["СIV", "СWV"], settings.SkipPrefixes);
    }

    [Fact]
    public void SettingsMovePrefixesAndOverrideEmptyPrefixGroup()
    {
        var settings = new ClashWallGroupSettings()
            .WithPrefixGroup("CWV-200", ClashWallGroup.Cut)
            .WithPrefixGroup("сwv - 100", ClashWallGroup.Skip)
            .WithPrefixGroup("СЖМ", ClashWallGroup.Cut)
            .WithPrefixGroup("СЖМ", ClashWallGroup.Manual)
            .WithPrefixGroup("", ClashWallGroup.Skip);

        Assert.Empty(settings.CutPrefixes);
        Assert.Equal(["СWV"], settings.SkipPrefixes);
        Assert.Equal(ClashWallGroup.Skip, settings.EmptyPrefixGroup);
        Assert.Equal(ClashWallGroup.Skip, settings.ClassifyPrefix(""));
        Assert.Equal(ClashWallGroup.Manual, settings.ClassifyPrefix("СЖМ"));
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
        Assert.Equal(ClashWallGroup.Skip, loaded.ClassifyPrefix(ClashWallPrefix.Extract("СIV - 120")));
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
    public void ScanSnapshotAggregatesSamplesAndFindsLocalWallPrefix()
    {
        ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build("Model_AR",
        [
            (10, "СЖМ - 200"),
            (11, "сжм-150"),
            (12, "СЖМ - 250"),
            (13, "СЖМ - 300"),
            (14, "CWV-100"),
            (15, ""),
            (16, "120-brick"),
        ]);

        Assert.Equal(["СWV", "СЖМ", ""], snapshot.Prefixes.Select(item => item.Prefix).ToArray());
        ClashWallPrefixStats szhm = snapshot.Prefixes.Single(item => item.Prefix == "СЖМ");
        Assert.Equal(4, szhm.WallCount);
        Assert.Equal(3, szhm.SampleComments.Length);

        var projectKey = ("Model_AR", @"C:\Model_AR.rvt", (string?)null);
        var localFirst = new ClashIssue("C1", "G", ClashStatus.New, "",
            new ClashElement(10, "Model_AR"), new ClashElement(99, "Model_OV"), null);
        var localSecond = new ClashIssue("C2", "G", ClashStatus.New, "",
            new ClashElement(99, "Model_OV"), new ClashElement(15, "Model_AR"), null);
        var linkedOnly = new ClashIssue("C3", "G", ClashStatus.New, "",
            new ClashElement(10, "Model_OV"), new ClashElement(99, "Model_VK"), null);

        Assert.Equal("СЖМ", ClashWallScanSnapshot.FindWallPrefix(localFirst, projectKey, snapshot.WallPrefixById));
        Assert.Equal("", ClashWallScanSnapshot.FindWallPrefix(localSecond, projectKey, snapshot.WallPrefixById));
        Assert.Null(ClashWallScanSnapshot.FindWallPrefix(linkedOnly, projectKey, snapshot.WallPrefixById));
    }

    [Fact]
    public void WallGroupsViewModelOrdersRowsTogglesAddsAndPreservesUnsavedEdits()
    {
        var initialSettings = new ClashWallGroupSettings(["СЖМ"], ["OLD"]);
        var snapshot = ClashWallScanSnapshot.Build("Model_AR",
        [
            (1, "СЖМ - 200"),
            (2, "CWV - 100"),
            (3, ""),
        ]);
        ClashWallGroupSettings? saved = null;
        var clashCounts = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["СЖМ"] = 4,
            ["СWV"] = 2,
            [""] = 1,
        };

        var vm = new ClashWallGroupsViewModel(
            initialSettings,
            snapshot,
            clashCounts,
            onRefreshFromModel: () => { },
            onSave: settings => saved = settings,
            onCancel: () => { });

        // Manual in-model first (non-empty then empty), then assigned in-model, then saved-only.
        // Note: Latin 'O' in "OLD" normalizes to Cyrillic 'О'.
        Assert.Equal(["СWV", "", "СЖМ", "ОLD"], vm.Rows.Select(row => row.Prefix).ToArray());
        Assert.True(vm.Rows[0].IsNeedsAttention);
        Assert.False(vm.Rows[3].IsInModel);

        // Toggle CWV to Cut and verify summary + save.
        vm.Rows[0].SetCutCommand.Execute(null);
        Assert.Equal(ClashWallGroup.Cut, vm.WorkingSettings.ClassifyPrefix("СWV"));
        Assert.Contains("Вырезать — 2 преф.", vm.SummaryText);

        // Refreshing from scan preserves unsaved toggle.
        ClashWallScanSnapshot updatedScan = ClashWallScanSnapshot.Build("Model_AR",
        [
            (1, "СЖМ - 200"),
            (2, "CWV - 100"),
            (4, "CIV - 120"),
        ]);
        vm.UpdateFromScan(updatedScan, clashCounts, isScanning: false);
        Assert.Equal(ClashWallGroup.Cut, vm.WorkingSettings.ClassifyPrefix("СWV"));
        Assert.Equal(ClashWallGroup.Manual, vm.Rows.Single(row => row.Prefix == "СIV").Group);

        // Manual add validation & normalization.
        vm.NewPrefixText = "123";
        vm.AddPrefixCommand.Execute(null);
        Assert.True(vm.HasAddPrefixError);

        vm.NewPrefixText = "  gkl-50";
        vm.AddPrefixCommand.Execute(null);
        Assert.False(vm.HasAddPrefixError);
        // Note: Latin 'K' in "gkl" normalizes to Cyrillic 'К'.
        Assert.Equal("GКL", vm.SelectedRow?.Prefix);

        vm.SaveCommand.Execute(null);
        Assert.NotNull(saved);
        Assert.Equal(["СWV", "СЖМ"], saved!.CutPrefixes);
        Assert.Equal(["ОLD"], saved.SkipPrefixes);
    }

    [Fact]
    public void SavedOnlyPrefixRemainsVisibleAfterToggleToManualAndRefresh()
    {
        var initialSettings = new ClashWallGroupSettings(cutPrefixes: ["СЖМ"], skipPrefixes: ["OLD"]);
        var snapshot = ClashWallScanSnapshot.Build("Model_AR", [(1, "СЖМ - 200")]);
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
}
