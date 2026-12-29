using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClashWorksModule.Tests;

// A host without Revit or WPF: it records what the view model asks for and runs posted work at once.
internal sealed class FakeHost : IClashReviewHost
{
    public event Action<ClashPaneUpdate>? FocusUpdated;
    public event Action<ClashWallScanSnapshot?>? WallScanCompleted;
    public event Action<ClashPaneRequest, ClashElement[], string?[]>? LinkSearchRequested;
    public event Action? ActiveDocumentChanged;
    public event Action? ReportDocumentReopened;

    public bool HasActiveDocument { get; set; }
    public bool IsReportDocumentActive { get; set; }
    public bool IsReportDocumentValid { get; set; }
    public bool IsReportDocumentEditable { get; set; }
    public bool IsImportDocumentValid { get; set; }
    public bool IsRequestQueued { get; set; }
    public bool CanSupersedePending { get; set; }
    public bool IsGroupingPending { get; set; }
    public bool IsWallScanPending { get; set; }
    public ClashPaneRequest? QueuedRequest { get; set; }
    public bool CanResolveResult { get; set; }
    public List<ClashOpeningSettings> Saved { get; } = [];
    public List<ClashWallGroupSettings> SavedWallGroups { get; } = [];
    public int WallScanRequests { get; private set; }
    public ClashWallScanScope? LastWallScanScope { get; private set; }
    public bool TryRaiseWallScanResult { get; set; } = true;

    public bool CanResolve(ClashIssue issue) => CanResolveResult;
    public bool WasZoneZoomedResult { get; set; } = true;
    public ClashIssue? OnlyZoomed { get; set; }
    public bool WasZoneZoomed(ClashIssue issue) => WasZoneZoomedResult && (OnlyZoomed is null || ReferenceEquals(issue, OnlyZoomed));
    public List<string>? PickFilesResult { get; set; }
    public IReadOnlyList<string>? PickReportFiles() => PickFilesResult;
    public void BeginImport() { }
    public int BindReportCalls { get; private set; }
    public void BindReport() => BindReportCalls++;
    public (string ModelName, string ModelPath, string? CentralPath) ImportProjectKey() => ("Model", @"C:\Model.rvt", null);
    public void OpenLog(ClashDocumentRole role) { }
    public List<(ClashPaneRequest Request, bool AllowSupersedePreview)> RaisedRequests { get; } = [];
    public bool TryRaise(ClashPaneRequest request, bool allowSupersedePreview)
    {
        RaisedRequests.Add((request, allowSupersedePreview));
        return TryRaiseResult;
    }
    public bool TryRaiseResult { get; set; } = true;
    public List<IReadOnlyList<ClashTest>> GroupedTests { get; } = [];
    public bool TryRaiseGrouping(IReadOnlyList<ClashTest> tests, (string ModelName, string ModelPath, string? CentralPath) projectKey)
    {
        GroupedTests.Add(tests);
        return true;
    }
    public bool TryRaiseWallScan(ClashWallScanScope scope)
    {
        WallScanRequests++;
        LastWallScanScope = scope;
        return TryRaiseWallScanResult;
    }
    public bool HasPendingClear { get; set; }
    public bool TryResolve(ClashIssue issue, Func<bool> save)
    {
        if (issue.Status == ClashStatus.Resolved || !save())
        {
            return false;
        }
        issue.MarkedResolved = true;
        return true;
    }
    public void ForgetUnresolvedLinks() { }
    public bool IsolateClash { get; set; }
    public bool HighlightClash { get; set; } = true;
    public bool ConfirmAutoFixResult { get; set; } = true;
    public Action? OnConfirmAutoFix { get; set; }
    public ClashAutoFixPlan? LastConfirmedAutoFixPlan { get; private set; }
    public bool ConfirmAutoFix(ClashAutoFixPlan plan)
    {
        LastConfirmedAutoFixPlan = plan;
        OnConfirmAutoFix?.Invoke();
        return ConfirmAutoFixResult;
    }
    public bool FailSettingsSave { get; set; }
    public int SettingsSaveAttempts { get; private set; }
    public void SaveSettings(ClashOpeningSettings settings)
    {
        SettingsSaveAttempts++;
        if (FailSettingsSave)
        {
            throw new UnauthorizedAccessException();
        }
        Saved.Add(settings);
    }
    public bool FailWallGroupSave { get; set; }
    public void SaveWallGroupSettings(ClashWallGroupSettings settings)
    {
        if (FailWallGroupSave)
        {
            throw new UnauthorizedAccessException();
        }
        SavedWallGroups.Add(settings);
    }
    public Action<Action> Dispatch { get; set; } = action => action();
    public void Post(Action action) => Dispatch(action);

    public void RaiseListPlacementCompleted(IReadOnlyList<ClashTest> tests) =>
        RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model", []) with
        {
            SourceTests = tests,
            IncludesListPlacement = true,
        });
    public void RaiseWallScanCompleted(ClashWallScanSnapshot? snapshot) => WallScanCompleted?.Invoke(snapshot);
    public void RaiseActiveDocumentChanged() => ActiveDocumentChanged?.Invoke();
    public void RaiseReportDocumentReopened() => ReportDocumentReopened?.Invoke();
    public void RaiseLinkSearch(ClashPaneRequest request, ClashElement[] missing) => LinkSearchRequested?.Invoke(request, missing, []);
}

public sealed class ClashReviewViewModelTests
{
    [Fact]
    public void HighlightToggleUpdatesTheViewWithoutChangingIsolationOrSettings()
    {
        var (vm, host) = Create();
        Assert.True(vm.HighlightClash);
        vm.IsolateClash = true;
        host.RaisedRequests.Clear();

        vm.HighlightClash = false;
        vm.HighlightClash = false;
        Assert.False(host.HighlightClash);
        var request = Assert.Single(host.RaisedRequests);
        Assert.IsType<ClashPaneApplyHighlight>(request.Request);
        Assert.True(request.AllowSupersedePreview);

        vm.HighlightClash = true;
        Assert.True(host.HighlightClash);
        Assert.IsType<ClashPaneApplyHighlight>(host.RaisedRequests.Last().Request);
        Assert.True(host.IsolateClash);
        Assert.Empty(host.Saved);
    }

    [Fact]
    public void IsolateToggleSetsHostAndRaisesApply()
    {
        var (vm, host) = Create();
        host.RaisedRequests.Clear();
        vm.IsolateClash = true;
        Assert.True(host.IsolateClash);
        Assert.IsType<ClashPaneApplyIsolation>(Assert.Single(host.RaisedRequests).Request);
    }

    [Fact]
    public void IsolateToggleTakesThePlaceOfAQueuedPreview()
    {
        var (vm, host) = Create();
        host.RaisedRequests.Clear();
        vm.IsolateClash = true;
        Assert.True(Assert.Single(host.RaisedRequests).AllowSupersedePreview);
    }

    [Fact]
    public void IsolateCheckboxWaitsForTheZoneZoomOfASelectedClash()
    {
        var (vm, host) = Create();
        ClashIssue issue = Issue("A");
        host.WasZoneZoomedResult = false;
        vm.SetSelection([issue], issue);
        Assert.False(vm.IsolateClashEnabled);

        host.WasZoneZoomedResult = true;
        var names = new List<string?>();
        vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);
        vm.SetSelection([issue], issue);
        Assert.True(vm.IsolateClashEnabled);
        Assert.Contains(nameof(ClashReviewViewModel.IsolateClashEnabled), names);

        vm.IsolateClash = true;
        // Only the zoomed row lights it: a second, not-zoomed row keeps the checkbox off.
        host.OnlyZoomed = issue;
        var other = Issue("B");
        vm.SetSelection([other], other);
        Assert.False(vm.IsolateClashEnabled);
        host.OnlyZoomed = null;
        // None switches the checkbox off; its value stays for the next zoom.
        vm.SetSelection([], null);
        Assert.False(vm.IsolateClashEnabled);
        Assert.True(vm.IsolateClash);
    }

    [Fact]
    public void FailedGroupSaveKeepsPreviousRulesAndAllowsRetry()
    {
        var (vm, host) = Create();
        var previous = vm.WallGroupSettings;
        var updated = new ClashWallGroupSettings(["ПМ"]);
        host.FailWallGroupSave = true;
        Assert.False(vm.ApplyWallGroupSettings(updated));
        Assert.Same(previous, vm.WallGroupSettings);
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        host.FailWallGroupSave = false;
        Assert.True(vm.ApplyWallGroupSettings(updated));
        Assert.Same(updated, vm.WallGroupSettings);
        Assert.Same(updated, Assert.Single(host.SavedWallGroups));
    }

    [Fact]
    public void SavedPrefixesDoNotShowClashCountsWithoutReport()
    {
        var rules = new ClashWallGroupSettings(floorCutPrefixes: ["ПМ"]);
        var vm = new ClashReviewViewModel(new FakeHost(), new ClashOpeningSettings(), NullLogger.Instance, rules);
        Assert.Equal("Нет отчёта", vm.WallGroupsSummaryText);
    }

    private static (ClashReviewViewModel Vm, FakeHost Host) Create()
    {
        var host = new FakeHost();
        return (new ClashReviewViewModel(host, new ClashOpeningSettings(), NullLogger.Instance), host);
    }

    private static ClashIssue Issue(string name, bool linkMissing = false)
    {
        var issue = new ClashIssue(name, "Group", ClashStatus.New, "", null, null, null);
        issue.IsLinkMissing = linkMissing;
        return issue;
    }

    [Fact]
    public void DefaultFiltersShowNewActiveReviewedAndUnknown()
    {
        var (vm, _) = Create();

        Assert.True(vm.ShowNew);
        Assert.True(vm.ShowActive);
        Assert.True(vm.ShowReviewed);
        Assert.False(vm.ShowApproved);
        Assert.False(vm.ShowResolved);
    }

    [Fact]
    public void CommandsAreDisabledWithoutSelectionOrReport()
    {
        var (vm, _) = Create();

        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.False(vm.ResolveCommand.CanExecute(null));
    }

    [Fact]
    public void ResolveStaysDisabledWhenNoReportIsLoadedEvenIfHostAllows()
    {
        var (vm, host) = Create();
        host.CanResolveResult = true;

        vm.SetSelection(new[] { Issue("A") }, Issue("A"));

        Assert.False(vm.ResolveCommand.CanExecute(null));
    }

    [Fact]
    public void FilterChangeRequestsRefreshOnlyWhenTheValueChanges()
    {
        var (vm, _) = Create();
        int refreshes = 0;
        vm.IssuesRefreshRequested += () => refreshes++;

        vm.ShowApproved = true;
        vm.ShowApproved = true;

        Assert.Equal(1, refreshes);
    }

    [Fact]
    public void FilterChangeNotifiesWithThePropertyName()
    {
        var (vm, _) = Create();
        var names = new List<string?>();
        vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        vm.ShowResolved = true;

        Assert.Contains(nameof(ClashReviewViewModel.ShowResolved), names);
    }

    [Fact]
    public void StatusUpdateIsShown()
    {
        var (vm, _) = Create();

        Assert.Equal(ClashMessageSeverity.Info, vm.StatusSeverity);

        vm.ApplyUpdate(new ClashPaneUpdate("Готово", null, false));

        Assert.Equal("Готово", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Info, vm.StatusSeverity);
    }

    [Fact]
    public void StatusUpdateTracksInfoWarningAndErrorSeverities()
    {
        var (vm, _) = Create();

        vm.ApplyUpdate(new ClashPaneUpdate("Коллизия не показана. См. журнал.", null, false) { Severity = ClashMessageSeverity.Error });
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, true));
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);

        vm.ApplyUpdate(new ClashPaneUpdate("Конфликт1 · закрыт рабочий набор: ОВ", null, false) { Severity = ClashMessageSeverity.Warning });
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);

        vm.ApplyUpdate(new ClashPaneUpdate("Готово", null, false));
        Assert.Equal(ClashMessageSeverity.Info, vm.StatusSeverity);
    }

    [Fact]
    public void SameSizeIgnoresAxisOrderButNotADifferentSection()
    {
        var type = new Box3D(0, 0, 0, 1, 2, 3);
        Assert.True(ClashSectionBoxMath.SameSize(type, new Box3D(5, 5, 5, 8, 6, 7), 0.01));
        Assert.False(ClashSectionBoxMath.SameSize(type, new Box3D(0, 0, 0, 1, 2, 4), 0.01));
    }

    [Fact]
    public async Task DroppedPreviewShowsTheHandlerReasonInThePanel()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "first.html", "Файл &gt; AR.rvt &gt; Стены");
        var (vm, host) = Create();
        host.IsImportDocumentValid = host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        await vm.ReadReportsAsync([report]);
        var issue = new ClashIssue("A", "", ClashStatus.New, "", new ClashElement(1, "Model"), new ClashElement(2, "AR"), null);
        vm.SetSelection([issue], issue);

        const string reason = "Не удалось однозначно найти оба элемента.";
        vm.ApplyUpdate(new ClashPaneUpdate(reason, null, true) { Severity = ClashMessageSeverity.Warning });

        Assert.Contains(reason, vm.OpeningSummaryText);
        Assert.Equal("", vm.StatusText);
    }

    [Theory]
    [InlineData((int)ClashOpeningActionKind.Update)]
    [InlineData((int)ClashOpeningActionKind.Merge)]
    public async Task BlockingPipesEnableCutAfterZoneZoom(int action)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "pipes.html", "Файл &gt; AR.rvt &gt; Перекрытия");
        var (vm, host) = Create();
        host.IsImportDocumentValid = host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        await vm.ReadReportsAsync([report]);
        var issue = new ClashIssue("155", "", ClashStatus.New, "", new ClashElement(1, "Model"), new ClashElement(2, "AR"), null);
        host.WasZoneZoomedResult = false;
        vm.SetSelection([issue], issue);
        var button = ClashOpeningPresentation.PlacementButton((ClashOpeningActionKind)action,
            ClashOpeningMode.Opening, expandsForPipes: true, blocked: false);
        var preview = new ClashOpeningPanelState(issue, false, "Расширить проём", button.Label, button.CanExecute, []);
        vm.ApplyUpdate(new ClashPaneUpdate(null, preview, true));
        Assert.False(vm.OpeningCommand.CanExecute(null));
        host.WasZoneZoomedResult = true;
        vm.SetSelection([issue], issue);
        Assert.Equal("Обновить отверстие", vm.OpeningButtonText);
        Assert.True(vm.OpeningCommand.CanExecute(null));
        vm.OpeningCommand.Execute(null);
        var press = Assert.IsType<ClashPaneExecute>(host.RaisedRequests.Last().Request);
        Assert.False(press.ResolveOnly);
        Assert.Same(issue, Assert.Single(press.Issues));
    }

    [Fact]
    public async Task PlacementWaitsForEverySelectedClashAndRejectsOversizedPreview()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "first.html", "Файл &gt; AR.rvt &gt; Стены");
        var (vm, host) = Create();
        host.IsImportDocumentValid = host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        await vm.ReadReportsAsync([report]);
        host.RaisedRequests.Clear();

        var large = new ClashIssue("A", "", ClashStatus.New, "", new ClashElement(1, "Model"), new ClashElement(2, "AR"), null);
        var small = large with { Name = "B" };
        vm.SetSelection([large], large);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.Same(large, Assert.IsType<ClashPanePreview>(Assert.Single(host.RaisedRequests).Request).Issue);
        const string reason = "Диагональ больше 3000 мм.";
        vm.ApplyUpdate(new ClashPaneUpdate(null, new ClashOpeningPanelState(large, true, reason, "Задание", false, [], ClashMessageSeverity.Error), true));
        Assert.False(vm.OpeningCommand.CanExecute(null));
        vm.SetSelection([large, small], small);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.Contains(reason, vm.OpeningSummaryText);

        vm.SetSelection([small], small);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        var valid = new ClashOpeningPanelState(small, true, "200 × 200", "Задание", true, []);
        vm.ApplyUpdate(new ClashPaneUpdate(null, valid, true));
        Assert.True(vm.OpeningCommand.CanExecute(null));
        // Without the clash zone zoom every correction button is off.
        host.WasZoneZoomedResult = false;
        vm.SetSelection([small], small);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.False(vm.ActiveCommand.CanExecute(null));
        host.WasZoneZoomedResult = true;
        vm.SetSelection([small, large], small);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        vm.ApplyUpdate(new ClashPaneUpdate(null, valid with { Issue = large }, true));
        Assert.True(vm.OpeningCommand.CanExecute(null));
        // One zoomed row is enough for a shared opening; none is not.
        host.OnlyZoomed = large;
        vm.SetSelection([small, large], small);
        Assert.True(vm.OpeningCommand.CanExecute(null));
        // The zoom is forgotten after the button was lit: the press sends nothing.
        host.WasZoneZoomedResult = false;
        host.RaisedRequests.Clear();
        vm.OpeningCommand.Execute(null);
        Assert.Empty(host.RaisedRequests);
        Assert.False(vm.OpeningCommand.CanExecute(null));
    }

    [Fact]
    public async Task BusySelectionRetriesAndOldSettingsPreviewCannotEnablePlacement()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "first.html", "Файл &gt; AR.rvt &gt; Стены");
        var (vm, host) = Create();
        host.IsImportDocumentValid = host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        await vm.ReadReportsAsync([report]);
        host.RaisedRequests.Clear();

        var issue = new ClashIssue("A", "", ClashStatus.New, "", new ClashElement(1, "Model"), new ClashElement(2, "AR"), null);
        host.IsRequestQueued = true;
        vm.SetSelection([issue], issue);
        Assert.Empty(host.RaisedRequests);
        Assert.False(vm.OpeningCommand.CanExecute(null));

        host.IsRequestQueued = false;
        vm.UpdateProgress();
        var original = Assert.IsType<ClashPanePreview>(Assert.Single(host.RaisedRequests).Request);
        host.IsRequestQueued = true;
        vm.PipeClearanceText = "75";
        vm.CommitSettingsCommand.Execute(null);

        host.IsRequestQueued = false;
        var old = new ClashOpeningPanelState(issue, true, "Old preview", "Задание", true, []);
        vm.ApplyUpdate(new ClashPaneUpdate(null, old, true));
        Assert.False(vm.OpeningCommand.CanExecute(null));
        var replacement = Assert.IsType<ClashPanePreview>(host.RaisedRequests.Last().Request);
        Assert.NotEqual(original.Settings, replacement.Settings);
        Assert.Equal(75, replacement.Settings.PipeClearanceMm);

        vm.ApplyUpdate(new ClashPaneUpdate(null, old with { SummaryText = "Current preview" }, true));
        Assert.True(vm.OpeningCommand.CanExecute(null));
        Assert.Equal("Current preview", vm.OpeningSummaryText);
    }

    [Fact]
    public async Task WallPairIsFixedOnlyOneAtATime()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "first.html", "Файл &gt; AR.rvt &gt; Стены");
        var (vm, host) = Create();
        host.IsImportDocumentValid = host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        await vm.ReadReportsAsync([report]);
        vm.LocalHostModeIndex = 1;

        var first = new ClashIssue("A", "", ClashStatus.New, "", new ClashElement(1, "Model"), new ClashElement(2, "Model"), null);
        ClashIssue second = first with { Name = "B" };
        var state = new ClashOpeningPanelState(first, true, "Стена", "Исправить стену", true, [], Kind: ClashPreviewKind.WallFix);
        vm.SetSelection([first], first);
        vm.ApplyUpdate(new ClashPaneUpdate(null, state, true));
        Assert.Equal("Исправить стену", vm.OpeningButtonText);
        Assert.Equal(2, vm.LocalHostModeIndex);
        Assert.False(vm.LocalHostModeEnabled);
        // Showing the trim must not save over the mode chosen for openings.
        Assert.Equal(ClashOpeningMode.Task, Assert.Single(host.Saved).LocalHostMode);
        Assert.True(vm.OpeningCommand.CanExecute(null));
        vm.OpeningCommand.Execute(null);
        Assert.Same(first, Assert.Single(Assert.IsType<ClashPaneExecute>(host.RaisedRequests.Last().Request).Issues));

        vm.SetSelection([first, second], second);
        vm.ApplyUpdate(new ClashPaneUpdate(null, state with { Issue = second, Kind = ClashPreviewKind.Placement }, true));
        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.Contains("по одной", vm.OpeningSummaryText);
        Assert.Equal(1, vm.LocalHostModeIndex);
        Assert.True(vm.LocalHostModeEnabled);
    }

    [Fact]
    public void WallPairKeepsItsModeAndButtonWhileRecalculatedOrMarkedActive()
    {
        var (vm, host) = Create();
        host.IsReportDocumentEditable = true;
        ClashIssue issue = Issue("A");
        var state = new ClashOpeningPanelState(issue, true, "Стена", "Исправить стену", true, [], Kind: ClashPreviewKind.WallFix);
        vm.SetSelection([issue], issue);
        vm.ApplyUpdate(new ClashPaneUpdate(null, state, true));

        vm.MaxTrimText = "700";
        vm.CommitSettingsCommand.Execute(null);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.Equal(2, vm.LocalHostModeIndex);
        Assert.Equal("Исправить стену", vm.OpeningButtonText);

        vm.ApplyUpdate(new ClashPaneUpdate(null, state, true));
        issue.MarkedStatus = ClashStatus.Active;
        vm.SetSelection([issue], issue);
        Assert.Equal(2, vm.LocalHostModeIndex);
        Assert.Equal("Исправить стену", vm.OpeningButtonText);
        Assert.False(vm.OpeningCommand.CanExecute(null));

        ClashIssue other = Issue("B");
        vm.SetSelection([other], other);
        Assert.Equal(0, vm.LocalHostModeIndex);
        Assert.True(vm.LocalHostModeEnabled);
    }

    [Fact]
    public void OpeningPreviewTracksInfoWarningAndErrorSeverities()
    {
        var (vm, host) = Create();
        host.IsReportDocumentEditable = true;
        ClashIssue issue = Issue("A");
        vm.SetSelection([issue], issue);

        vm.ApplyUpdate(new ClashPaneUpdate(null,
            new ClashOpeningPanelState(issue, true, "Чисто! Пересечения нет.", "Создать задание", false, [], ClashMessageSeverity.Success),
            UpdateOpeningPreview: true));
        Assert.Equal(ClashMessageSeverity.Success, vm.OpeningSummarySeverity);
        vm.ApplyUpdate(new ClashPaneUpdate(null,
            new ClashOpeningPanelState(issue, true, "Стена · 200 × 200 × 200 мм", "Создать задание", true, [], ClashMessageSeverity.Info),
            UpdateOpeningPreview: true));
        Assert.Equal(ClashMessageSeverity.Info, vm.OpeningSummarySeverity);

        vm.ApplyUpdate(new ClashPaneUpdate(null,
            new ClashOpeningPanelState(issue, true, "Стена · 200 × 200 × 200 мм · у края", "Создать задание", true, [], ClashMessageSeverity.Warning),
            UpdateOpeningPreview: true));
        Assert.Equal(ClashMessageSeverity.Warning, vm.OpeningSummarySeverity);

        vm.ApplyUpdate(new ClashPaneUpdate(null,
            new ClashOpeningPanelState(issue, true, "Элемент не измерен.", "Создать задание", false, [], ClashMessageSeverity.Error),
            UpdateOpeningPreview: true));
        Assert.Equal(ClashMessageSeverity.Error, vm.OpeningSummarySeverity);
    }

    [Fact]
    public void OpenReportWithoutActiveDocumentExplainsAndStops()
    {
        var (vm, host) = Create();
        host.HasActiveDocument = false;

        vm.OpenReportCommand.Execute(null);

        Assert.Equal("Откройте модель.", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
    }

    [Fact]
    public void OpeningThresholdsReachTheirOwnSettings()
    {
        var (vm, host) = Create();
        vm.MinOpeningDiagonalText = "80";
        vm.EdgeMarginText = "90";

        vm.CommitSettingsCommand.Execute(null);

        ClashOpeningSettings saved = Assert.Single(host.Saved);
        Assert.Equal((80d, 90d), (saved.MinOpeningDiagonalMm, saved.EdgeMarginMm));
    }

    [Fact]
    public void SmallestDiagonalAboveTheLargestIsAnError()
    {
        var (vm, host) = Create();
        vm.MinOpeningDiagonalText = "3500";

        vm.CommitSettingsCommand.Execute(null);

        Assert.True(vm.HasSettingsError);
        Assert.Empty(host.Saved);
    }

    [Fact]
    public void SettingsInvalidNumberShowsErrorAndSavesNothing()
    {
        var (vm, host) = Create();
        vm.PipeClearanceText = "много";

        vm.CommitSettingsCommand.Execute(null);

        Assert.True(vm.HasSettingsError);
        Assert.Empty(host.Saved);
    }

    [Fact]
    public void ClosingLimitsKeepsValidValuesAndRestoresTheLastOnesOtherwise()
    {
        var (vm, host) = Create();
        vm.MaxTrimText = "700";
        vm.CommitOrRestoreSettings();
        Assert.Equal(700, Assert.Single(host.Saved).MaxTrimMm);

        vm.MaxTrimText = "много";
        vm.CommitOrRestoreSettings();

        Assert.False(vm.HasSettingsError);
        Assert.Equal("700", vm.MaxTrimText);
        Assert.Single(host.Saved);
    }

    [Fact]
    public void ModeChosenBesideAWrongLimitIsKept()
    {
        var (vm, host) = Create();
        vm.MaxTrimText = "много";
        vm.LocalHostModeIndex = 1;
        vm.CommitOrRestoreSettings();

        Assert.Equal(1, vm.LocalHostModeIndex);
        Assert.Equal(ClashOpeningMode.Task, Assert.Single(host.Saved).LocalHostMode);
    }

    [Fact]
    public void SaveSettingsKeepsWindowOpenUntilBothTabsAreSaved()
    {
        var (vm, host) = Create();
        var counts = new Dictionary<ClashGroupKey, int> { [new(ClashHostKind.Wall, "ПМ")] = 1 };
        var groups = new ClashWallGroupsViewModel(new ClashWallGroupSettings(), null, counts,
            () => { }, settings => vm.ApplyWallGroupSettings(settings) ? null : vm.StatusText);
        Assert.Single(groups.Rows).SetCutCommand.Execute(null);

        vm.PipeClearanceText = "";
        Assert.False(vm.TrySaveSettings(groups));
        Assert.True(vm.HasSettingsError);
        Assert.Empty(host.SavedWallGroups);

        vm.PipeClearanceText = "75";
        host.FailSettingsSave = true;
        Assert.False(vm.TrySaveSettings(groups));
        Assert.Equal(1, host.SettingsSaveAttempts);
        vm.CommitSettingsCommand.Execute(null);
        Assert.False(vm.HasSettingsError);
        Assert.True(vm.SettingsSaveFailed);
        Assert.Equal(1, host.SettingsSaveAttempts);
        Assert.Empty(host.SavedWallGroups);

        host.FailSettingsSave = false;
        host.FailWallGroupSave = true;
        Assert.False(vm.TrySaveSettings(groups));
        Assert.False(vm.HasSettingsError);
        Assert.False(vm.SettingsSaveFailed);
        Assert.Equal(2, host.SettingsSaveAttempts);
        Assert.True(groups.HasUnsavedChanges);

        host.FailWallGroupSave = false;
        Assert.True(vm.TrySaveSettings(groups));
        Assert.False(groups.HasUnsavedChanges);
        Assert.Equal(75, Assert.Single(host.Saved).PipeClearanceMm);
        Assert.Single(host.SavedWallGroups);
    }

    [Fact]
    public void SettingsValidEditIsSavedOnceAndUnchangedCommitIsSilent()
    {
        var (vm, host) = Create();
        vm.PipeClearanceText = "75";

        vm.CommitSettingsCommand.Execute(null);
        vm.CommitSettingsCommand.Execute(null);

        Assert.False(vm.HasSettingsError);
        ClashOpeningSettings saved = Assert.Single(host.Saved);
        Assert.Equal(75, saved.PipeClearanceMm);
    }

    [Fact]
    public void SelectionBlockedRowsAreHandedBackToTheGrid()
    {
        var (vm, _) = Create();
        ClashIssue blocked = Issue("A", linkMissing: true);
        ClashIssue free = Issue("B");
        ClashIssue[]? removed = null;
        vm.DeselectRequested += items => removed = items;

        vm.SetSelection(new[] { blocked, free }, blocked);

        Assert.Equal(new[] { blocked }, removed);
    }

    [Fact]
    public async Task FailedReportReadShowsImportFailureAndClearsProgress()
    {
        var (vm, _) = Create();
        string missing = Path.Combine(Path.GetTempPath(), "clash-missing-" + Guid.NewGuid() + ".html");

        await vm.ReadReportsAsync([missing]);

        Assert.StartsWith("Отчёт не прочитан", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        Assert.False(vm.ProgressActive);
    }

    // The report is read on a worker thread; the import is posted back and must not touch the disposed host after Close.
    [Fact]
    public async Task PostedImportRunsOnlyWhileTheWindowIsOpen()
    {
        string report = Path.Combine(Path.GetTempPath(), "clash-report-" + Guid.NewGuid() + ".html");
        File.WriteAllText(report,
            """<table class="mainTable"><tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr><tr><td>Clash 1</td><td>Active</td><td>Element ID: 1</td></tr></table>""");
        try
        {
            var (closed, closedHost) = Create();
            closedHost.IsImportDocumentValid = true;
            closed.Close();
            await closed.ReadReportsAsync([report]);

            Assert.Equal(0, closedHost.BindReportCalls);

            var (open, openHost) = Create();
            openHost.IsImportDocumentValid = true;
            await open.ReadReportsAsync([report]);

            Assert.Equal(1, openHost.BindReportCalls);
        }
        finally
        {
            File.Delete(report);
        }
    }

    // A minimal report whose rows name one element each: an empty path stays in the open model, a path names another one.
    private static string WriteReport(string directory, string name, params (string Row, string Path)[] rows)
    {
        string markup = string.Join("", rows.Select((row, index) =>
            $"<tr><td>{row.Row}</td><td>Active</td><td>Element ID: {10 + index}</td><td>{row.Path}</td></tr>"));
        string path = Path.Combine(directory, name);
        File.WriteAllText(path,
            $"<table class=\"mainTable\"><tr class=\"headerRow\"><td>Clash Name</td><td>Status</td><td>Item ID</td><td>Path</td></tr>{markup}</table>");
        return path;
    }

    [Fact]
    public async Task LinksSkippedInAnotherDocumentLoadOnReturn()
    {
        using var temp = new TestSupport.TempDirectory();
        // The import ends while another file is active.
        var (_, host) = await ImportReportsAsync(WritePairedReport(temp.Create(), "report.html", @"C:\Arch.rvt"));
        host.RaiseActiveDocumentChanged();
        Assert.Empty(host.RaisedRequests);

        host.IsReportDocumentActive = true;
        host.RaiseActiveDocumentChanged();

        _ = Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request);
    }

    [Fact]
    public async Task QueuedLinkLoadDroppedByDocumentSwitchRunsAgain()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, host) = await ImportReportsAsync(WritePairedReport(temp.Create(), "report.html", @"C:\Arch.rvt"));
        host.IsReportDocumentActive = true;
        vm.UpdateProgress();
        host.RaisedRequests.Clear();

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false) { DeferredLinksSummary = "summary" });

        Assert.Equal("summary", Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request).Summary);
    }

    [Fact]
    public async Task LinkSearchFinishedInAnotherDocumentRunsAgainOnReturn()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, host) = await ImportReportsAsync(WritePairedReport(temp.Create(), "report.html", @"C:\Arch.rvt"));
        var finished = new TaskCompletionSource<Action>();
        host.Dispatch = finished.SetResult;
        host.RaiseLinkSearch(new ClashPaneLoadLinks([], "report.html", "summary"), []);
        (await finished.Task.WaitAsync(TimeSpan.FromSeconds(10)))();
        host.RaisedRequests.Clear();

        host.IsReportDocumentActive = true;
        host.RaiseActiveDocumentChanged();

        Assert.Equal("summary", Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request).Summary);
    }

    [Fact]
    public async Task ReopenedReportModelRescansMarksAndReloadsLinks()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, host) = await ImportReportsAsync(WritePairedReport(temp.Create(), "report.html", @"C:\Arch.rvt"));
        host.RaiseListPlacementCompleted(Assert.Single(host.GroupedTests));
        host.IsReportDocumentActive = true;
        host.RaisedRequests.Clear();
        int scans = host.WallScanRequests;

        host.RaiseReportDocumentReopened();

        Assert.Equal(scans + 1, host.WallScanRequests);
        _ = Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request);
    }

    [Theory]
    [InlineData(@"C:\Model.rvt", @"c:\model.rvt", true)]
    [InlineData(@"C:\Model.rvt", @"C:\Other.rvt", false)]
    [InlineData("", "", false)]
    [InlineData(null, null, false)]
    public void ReopenedModelIsRecognizedByItsPath(string? report, string? active, bool same)
    {
        Assert.Equal(same, ClashReportModel.IsSamePath(report, active));
    }

    private static async Task<(ClashReviewViewModel Vm, FakeHost Host)> ImportReportsAsync(params string[] reportPaths)
    {
        var (vm, host) = Create();
        host.IsImportDocumentValid = true;
        await vm.ReadReportsAsync(reportPaths);
        return (vm, host);
    }

    [Fact]
    public async Task LinkRowsShowUncheckedThenMissingOrConnected()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, _) = await ImportReportsAsync(WritePairedReport(temp.Create(), "report.html", @"C:\Arch.rvt"));
        Assert.Equal("не проверена", Assert.Single(vm.LinkRows).StateText);

        ClashElement link = Assert.Single(vm.ProjectIssues).SecondElement!;
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false) { MissingLinks = [link], ReplaceMissingLinks = true });
        ClashLinkRow row = Assert.Single(vm.LinkRows);
        Assert.Equal(("Arch", "не найдена"), (row.Name, row.StateText));

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false) { MissingLinks = [], ReplaceMissingLinks = true });
        Assert.Equal("подключена", Assert.Single(vm.LinkRows).StateText);
    }

    [Fact]
    public async Task DeferredImportBlocksAnotherOpenBeforeTheDispatcherRuns()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "first.html", ("First", ""));
        var (vm, host) = Create();
        var pending = new Queue<Action>();
        host.Dispatch = pending.Enqueue;
        host.HasActiveDocument = true;
        host.IsImportDocumentValid = true;

        await vm.ReadReportsAsync([report]);
        vm.OpenReportCommand.Execute(null);
        Assert.Equal("Дождитесь загрузки отчёта.", vm.StatusText);
        Assert.True(vm.ProgressActive);
        foreach (Action action in pending)
        {
            action();
        }
        Assert.Equal(1, host.BindReportCalls);
        Assert.False(vm.ProgressActive);
    }

    [Fact]
    public async Task DeferredImportDoesNotUpdateClosedWindow()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WriteReport(directory, "first.html", ("First", ""));
        string second = WriteReport(directory, "second.html", ("Second", ""));
        var (vm, host) = Create();
        var pending = new Queue<Action>();
        host.Dispatch = pending.Enqueue;
        host.IsImportDocumentValid = true;

        await vm.ReadReportsAsync([first, second]);
        vm.Close();
        var changes = new List<string?>();
        vm.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
        foreach (Action action in pending)
        {
            action();
        }
        Assert.Empty(changes);
        Assert.Equal(0, host.BindReportCalls);
    }

    [Fact]
    public async Task SwitchingReportsClearsThePreviousImageWithoutGridEvents()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WriteReport(directory, "first.html", ("First", ""));
        string second = WriteReport(directory, "second.html", ("Second", ""));
        var (vm, _) = await ImportReportsAsync(first, second);
        string? image = null;
        vm.PreviewChanged += path => image = path;
        var issue = Assert.Single(vm.ProjectIssues) with { ImagePath = "first.png" };
        vm.SetSelection([issue], issue);
        Assert.Equal("first.png", image);

        vm.SelectedReportIndex = 1;
        Assert.Null(image);
    }
    [Fact]
    public async Task UnloadPublishesOnlyTheFinalSelectionAndHidesPendingGroupingAfterLastReport()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WriteReport(directory, "first.html", ("First", ""));
        string second = WriteReport(directory, "second.html", ("Second", ""));
        var (vm, host) = await ImportReportsAsync(first, second);
        var selections = new List<int>();
        var captions = new List<string>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.SelectedReportIndex))
            {
                selections.Add(vm.SelectedReportIndex);
            }
            if (args.PropertyName == nameof(vm.ReportButtonText))
            {
                captions.Add(vm.ReportButtonText);
            }
        };

        vm.OpenReportCommand.Execute(null);
        Assert.Equal("Second", Assert.Single(vm.ProjectIssues).Name);
        Assert.Equal(0, Assert.Single(selections));
        Assert.Empty(captions);

        host.IsGroupingPending = true;
        vm.UpdateProgress();
        Assert.True(vm.ProgressActive);
        vm.OpenReportCommand.Execute(null);
        vm.UpdateProgress();
        Assert.False(vm.ProgressActive);
        Assert.Equal(new[] { 0, -1 }, selections);
        Assert.Equal(vm.ReportButtonText, Assert.Single(captions));
    }
    [Fact]
    public async Task ReportButtonUnloadsOnlyTheSelectionThenReturnsToImport()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WriteReport(directory, "first.html", ("First", ""));
        string second = WriteReport(directory, "second.html", ("Second", ""));
        string third = WriteReport(directory, "third.html", ("Third", ""));
        var (vm, host) = Create();
        host.IsImportDocumentValid = true;
        string initialStatus = vm.StatusText;
        string initialButton = vm.ReportButtonText;
        var captions = new List<string>();
        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(vm.ReportButtonText))
            {
                captions.Add(vm.ReportButtonText);
            }
        };

        await vm.ReadReportsAsync([first, second, third]);
        Assert.Equal("Выгрузить текущий отчёт", Assert.Single(captions));
        vm.SelectedReportIndex = 1;
        host.IsRequestQueued = true;
        vm.OpenReportCommand.Execute(null);
        Assert.Equal(3, vm.ReportFileChoices.Length);
        host.IsRequestQueued = false;
        vm.OpenReportCommand.Execute(null);
        Assert.Equal(new[] { "first.html", "third.html" }, vm.ReportFileChoices);
        Assert.Equal(1, vm.SelectedReportIndex);
        Assert.Equal("Third", Assert.Single(vm.ProjectIssues).Name);
        Assert.True(File.Exists(second));

        vm.OpenReportCommand.Execute(null);
        Assert.Equal("First", Assert.Single(vm.ProjectIssues).Name);
        Assert.Equal("Выгрузить текущий отчёт", vm.ReportButtonText);

        vm.OpenReportCommand.Execute(null);
        Assert.Empty(vm.ProjectIssues);
        Assert.Empty(vm.ReportFileChoices);
        Assert.Equal(-1, vm.SelectedReportIndex);
        Assert.Empty(vm.IssueCountText);
        Assert.Equal(initialStatus, vm.StatusText);
        Assert.Equal(initialButton, captions[^1]);
        Assert.Equal("Открыть отчёт Navisworks…", vm.ReportButtonText);
        await vm.ReadReportsAsync([second]);
        Assert.Equal("Second", Assert.Single(vm.ProjectIssues).Name);
    }

    [Fact]
    public async Task TwoReportsWithModelClashesAreBothKeptAndTheFirstIsShown()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string first = WriteReport(directory, "first.html", ("First clash", ""));
            string second = WriteReport(directory, "second.html", ("Second clash", ""));
            var (vm, _) = await ImportReportsAsync(first, second);

            Assert.Equal(new[] { "first.html", "second.html" }, vm.ReportFileChoices);
            Assert.Equal(0, vm.SelectedReportIndex);
            Assert.Equal("First clash", Assert.Single(vm.ProjectIssues).Name);
            Assert.StartsWith("Отчётов: 2", vm.StatusText);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task SwitchingTheReportChoiceShowsThatFilesClashes()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string first = WriteReport(directory, "first.html", ("First clash", ""));
            string second = WriteReport(directory, "second.html", ("Second clash", ""));
            var (vm, host) = await ImportReportsAsync(first, second);
            host.IsReportDocumentActive = true;
            var firstScan = ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "А-1")]) with { SourceTests = host.GroupedTests[0], IncludesListPlacement = true };
            int refreshes = 0;
            vm.IssuesRefreshRequested += () => refreshes++;
            host.RaiseWallScanCompleted(firstScan);
            Assert.True(vm.HasListPlacement);
            Assert.Equal(1, refreshes);

            vm.SelectedReportIndex = 1;

            Assert.Equal(1, vm.SelectedReportIndex);
            Assert.Equal("Second clash", Assert.Single(vm.ProjectIssues).Name);
            Assert.Contains("second.html", vm.StatusText);

            Assert.Null(vm.LastWallScan);
            var secondScan = ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "Б-1")]) with { SourceTests = host.GroupedTests[1] };
            host.RaiseWallScanCompleted(secondScan);
            host.RaiseWallScanCompleted(firstScan);
            Assert.Same(secondScan, vm.LastWallScan);
            Assert.Equal("Б", vm.ProjectIssues[0].WallCommentPrefix);

            vm.SelectedReportIndex = 0;
            Assert.Same(firstScan, vm.LastWallScan);
            Assert.Equal("А", vm.ProjectIssues[0].WallCommentPrefix);

            Assert.Equal("First clash", Assert.Single(vm.ProjectIssues).Name);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task ReportWithoutModelClashesIsDroppedFromTheChoiceList()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string kept = WriteReport(directory, "kept.html", ("Kept clash", ""));
            string foreign = WriteReport(directory, "foreign.html", ("Foreign clash", "Файл &gt; AR.nwc &gt; Стены"));
            var (vm, _) = await ImportReportsAsync(kept, foreign);

            Assert.Equal(new[] { "kept.html" }, vm.ReportFileChoices);
            Assert.Equal(0, vm.SelectedReportIndex);
            Assert.Equal("Kept clash", Assert.Single(vm.ProjectIssues).Name);
            Assert.DoesNotContain("foreign.html", vm.StatusText);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void SuccessNeverOutweighsAProblemWhenStatusesMerge()
    {
        Assert.True(ClashMessageSeverity.Info < ClashMessageSeverity.Success);
        Assert.True(ClashMessageSeverity.Success < ClashMessageSeverity.Warning);
        Assert.True(ClashMessageSeverity.Warning < ClashMessageSeverity.Error);
    }

    [Fact]
    public async Task ReportsWithoutAnyModelClashesLeaveTheWindowEmpty()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string foreign = WriteReport(directory, "foreign.html", ("Foreign clash", "Файл &gt; AR.nwc &gt; Стены"));
            var (vm, host) = await ImportReportsAsync(foreign);

            Assert.Empty(vm.ReportFileChoices);
            Assert.Empty(vm.ProjectIssues);
            Assert.StartsWith("Отлично! В модели", vm.StatusText);
            Assert.Equal(ClashMessageSeverity.Success, vm.StatusSeverity);
            Assert.Equal(0, host.BindReportCalls);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task UnrecognizedFileIsNotGreen()
    {
        using var temp = new TestSupport.TempDirectory();
        string junk = Path.Combine(temp.Create(), "junk.html");
        File.WriteAllText(junk, "<html><body>not a report</body></html>");

        var (vm, _) = await ImportReportsAsync(junk);

        Assert.Contains("Нужен HTML-отчёт", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
    }

    [Fact]
    public async Task UnrecognizedFileIsNamedNextToAnotherModelsReport()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string foreign = WriteReport(directory, "foreign.html", ("Foreign clash", "Файл &gt; AR.nwc &gt; Стены"));
        string junk = Path.Combine(directory, "junk.html");
        File.WriteAllText(junk, "<html><body>not a report</body></html>");

        var (vm, _) = await ImportReportsAsync(foreign, junk);

        Assert.Contains("Не прочитаны: junk.html", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
    }

    [Fact]
    public async Task GreenDoesNotSpreadFromAResolvedClashToTheNextStatus()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "report.html", ("First clash", ""), ("Second clash", ""));
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = true;
        host.CanResolveResult = true;
        ClashIssue resolved = vm.ProjectIssues[0];
        vm.SetSelection([resolved], resolved);
        vm.ResolveCommand.Execute(null);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, resolved));
        await vm.PendingResolution;
        Assert.Equal(ClashMessageSeverity.Success, vm.StatusSeverity);

        vm.ApplyUpdate(new ClashPaneUpdate("Следующая коллизия.", null, false));

        Assert.Contains("статус «Исправлено»", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Info, vm.StatusSeverity);
    }

    [Fact]
    public async Task ReportStillBeingWrittenPointsToTheLog()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "busy.html", ("Clash", ""));
        using var writer = new FileStream(report, FileMode.Open, FileAccess.Write, FileShare.Read);

        var (vm, _) = await ImportReportsAsync(report);

        Assert.Contains("См. журнал", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
    }

    [Fact]
    public async Task UnreadableReportIsNamedInTheSummary()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string good = WriteReport(directory, "good.html", ("Kept clash", ""));
            string missing = Path.Combine(directory, "missing.html");
            var (vm, _) = await ImportReportsAsync(good, missing);

            Assert.Equal(new[] { "good.html" }, vm.ReportFileChoices);
            Assert.Contains("Не прочитаны", vm.StatusText);
            Assert.Contains("missing.html", vm.StatusText);
            Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task CleanReportImportClearsErrorStatus()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string good = WriteReport(directory, "good.html", ("Kept clash", ""));
            var (vm, _) = await ImportReportsAsync(good);

            Assert.Equal(ClashMessageSeverity.Info, vm.StatusSeverity);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData((int)ClashPreviewKind.Placement)]
    [InlineData((int)ClashPreviewKind.WallFix)]
    [InlineData((int)ClashPreviewKind.ResolveOnly)]
    public async Task OnlyResolveCanRunWithoutZoneZoom(int kind)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "report.html", @"C:\Model.rvt", "New");
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        host.CanResolveResult = true;
        host.WasZoneZoomedResult = false;
        ClashIssue issue = Assert.Single(vm.ProjectIssues);
        vm.SetSelection([issue], issue);
        var preview = new ClashOpeningPanelState(issue, true, "Preview", "Fix", true, [], Kind: (ClashPreviewKind)kind);
        vm.ApplyUpdate(new ClashPaneUpdate(null, preview, true));

        Assert.True(vm.ResolveCommand.CanExecute(null));
        Assert.False(vm.ActiveCommand.CanExecute(null));
        Assert.False(vm.OpeningCommand.CanExecute(null));

        host.WasZoneZoomedResult = true;
        vm.SetSelection([issue], issue);
        Assert.True(vm.ActiveCommand.CanExecute(null));
        Assert.True(vm.OpeningCommand.CanExecute(null));
    }

    [Fact]
    public async Task ClearPreviewResolvesOnlyAfterButtonClickAndLayerCheck()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "report.html", ("First clash", ""));
        File.WriteAllText(report, File.ReadAllText(report).Replace("<td>Active</td>", "<td>New</td>"));
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = true;
        host.CanResolveResult = true;
        ClashIssue issue = Assert.Single(vm.ProjectIssues);
        vm.SetSelection([issue], issue);
        vm.UpdateProgress();
        host.RaisedRequests.Clear();

        var preview = new ClashOpeningPanelState(issue, false, "Чисто! Пересечения нет.",
            "Создать отверстие", false, [], ClashMessageSeverity.Success);
        vm.ApplyUpdate(new ClashPaneUpdate(null, preview, true));
        Assert.Equal(ClashMessageSeverity.Success, vm.OpeningSummarySeverity);
        Assert.True(vm.ResolveCommand.CanExecute(null));
        vm.ResolveCommand.Execute(null);

        Assert.Same(issue, Assert.IsType<ClashPaneResolve>(Assert.Single(host.RaisedRequests).Request).Issue);
        Assert.DoesNotContain("<td>Resolved</td>", File.ReadAllText(report));
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, issue));
        await vm.PendingResolution;

        Assert.Equal(ClashStatus.Resolved, issue.Status);
        Assert.Contains("<td>Resolved</td>", File.ReadAllText(report));
    }

    [Fact]
    public async Task ResolveWritesIntoTheSelectedReportFile()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string first = WriteReport(directory, "first.html", ("First clash", ""));
            string second = WriteReport(directory, "second.html", ("Second clash", ""));
            var (vm, host) = await ImportReportsAsync(first, second);
            host.IsReportDocumentActive = true;
            host.CanResolveResult = true;

            vm.SelectedReportIndex = 1;
            ClashIssue issue = Assert.Single(vm.ProjectIssues);
            vm.SetSelection([issue], issue);

            Assert.True(vm.ResolveCommand.CanExecute(null));
            host.RaisedRequests.Clear();
            vm.ResolveCommand.Execute(null);

            Assert.Same(issue, Assert.IsType<ClashPaneResolve>(Assert.Single(host.RaisedRequests).Request).Issue);
            Assert.DoesNotContain("<td>Resolved</td>", File.ReadAllText(second));
            vm.ApplyUpdate(new ClashPaneUpdate("Пересечение осталось.", null, false) { Severity = ClashMessageSeverity.Error });
            Assert.DoesNotContain("<td>Resolved</td>", File.ReadAllText(second));

            vm.ResolveCommand.Execute(null);
            vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, issue));
            await vm.PendingResolution;

            Assert.Contains("<td>Resolved</td>", File.ReadAllText(second));
            Assert.DoesNotContain("<td>Resolved</td>", File.ReadAllText(first));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task StatusFilterRefreshesTheListAfterResolvingAClash()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "report.html", ("First clash", ""), ("Second clash", ""));
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = true;
        host.CanResolveResult = true;
        ClashIssue resolved = vm.ProjectIssues[0];
        ClashIssue active = vm.ProjectIssues[1];
        ClashIssue[] visible = vm.ProjectIssues.Where(vm.IsListed).ToArray();
        vm.IssuesRefreshRequested += () => visible = vm.ProjectIssues.Where(vm.IsListed).ToArray();

        Assert.Equal(2, visible.Length);
        Assert.False(vm.ShowResolved);
        vm.SetSelection([resolved], resolved);
        vm.ResolveCommand.Execute(null);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, resolved));
        await vm.PendingResolution;

        Assert.Same(active, Assert.Single(visible));
        Assert.Equal("Нерешённых: 1 из 2 · в списке: 1", vm.IssueCountText);

        vm.ShowResolved = true;
        Assert.Equal(2, visible.Length);
        vm.ShowActive = false;
        Assert.Same(resolved, Assert.Single(visible));
        vm.ShowResolved = false;
        Assert.Empty(visible);
        Assert.Equal("Нерешённых: 1 из 2 · в списке: 0", vm.IssueCountText);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task ResolvingSelectsTheNextUnresolvedClash(int resolved, int expected)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "report.html", ("First clash", ""), ("Second clash", ""));
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = true;
        host.CanResolveResult = true;
        ClashIssue[] issues = vm.ProjectIssues;
        vm.VisibleIssueSource = () => issues;
        ClashIssue? selected = null;
        vm.SelectIssueRequested += issue => selected = issue;
        vm.SetSelection([issues[resolved]], issues[resolved]);

        vm.ResolveCommand.Execute(null);
        host.HasPendingClear = true;
        host.RaisedRequests.Clear();
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, issues[resolved]));
        await vm.PendingResolution;

        Assert.Same(issues[expected], selected);
        Assert.Contains(host.RaisedRequests, raised => raised.Request is ClashPaneClearHighlight);

        vm.ApplyUpdate(new ClashPaneUpdate("Связь заменена.", null, true));
        Assert.Contains("статус «Исправлено»", vm.StatusText);
        Assert.Contains("Связь заменена.", vm.StatusText);
    }

    [Theory]
    [InlineData("Active")]
    [InlineData("Reviewed")]
    [InlineData("Approved")]
    public async Task HeldStatusBlocksPlacementUntilActivityIsRemoved(string status)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "report.html", @"C:\Model.rvt");
        File.WriteAllText(report, File.ReadAllText(report).Replace("<td>Active</td>", $"<td>{status}</td>"));
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentEditable = true;
        ClashIssue issue = Assert.Single(vm.ProjectIssues);
        host.RaisedRequests.Clear();
        vm.SetSelection([issue], issue);

        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.Contains("запрещает", vm.OpeningSummaryText);
        Assert.DoesNotContain(host.RaisedRequests, raised => raised.Request is ClashPanePreview);

        if (status != "Active")
        {
            Assert.False(vm.ActiveCommand.CanExecute(null));
            return;
        }

        Assert.True(vm.IsSelectedActive);
        vm.ActiveCommand.Execute(null);
        await vm.PendingResolution;

        Assert.Contains("<td>New</td>", File.ReadAllText(report));
        Assert.Equal(ClashStatus.New, issue.Status);
        Assert.Equal("Сделать активной", vm.ActiveButtonText);
        Assert.False(vm.IsSelectedActive);
        Assert.Contains(host.RaisedRequests, raised => raised.Request is ClashPanePreview);
    }

    [Theory]
    [InlineData("New", "Active")]
    [InlineData("Resolved", "Resolved")]
    [InlineData("Approved", "Approved")]
    public async Task ForbiddenOpeningMarksOnlyAnOpenClashActive(string before, string after)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "report.html", @"C:\Model.rvt", before);
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentEditable = true;
        ClashIssue issue = Assert.Single(vm.ProjectIssues);
        vm.SetSelection([issue], issue);

        vm.ApplyUpdate(new ClashPaneUpdate(null, new ClashOpeningPanelState(issue, false, "запрещено", "Вырезать отверстие",
            false, [], ClashMessageSeverity.Error, Forbidden: true), true));
        await vm.PendingResolution;

        Assert.Contains($"<td>{after}</td>", File.ReadAllText(report));
        Assert.Equal(Enum.Parse<ClashStatus>(after), issue.Status);
    }

    [Fact]
    public async Task EverySelectedForbiddenRowIsMarkedActiveByOneWrite()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, host, report) = await SelectTwoOpenRowsAsync(temp);
        ClashIssue[] rows = vm.ProjectIssues;

        RefuseRequestedPreview(vm, host);
        await vm.PendingResolution;
        Assert.DoesNotContain("<td>Active</td>", File.ReadAllText(report));

        RefuseRequestedPreview(vm, host);
        await vm.PendingResolution;
        Assert.All(rows, row => Assert.Equal(ClashStatus.Active, row.Status));
    }

    // The collected refusal is written even when the other row never gets its check.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CollectedRefusalSurvivesLeavingTheSelection(bool close)
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, host, report) = await SelectTwoOpenRowsAsync(temp);
        ClashIssue[] rows = vm.ProjectIssues;
        RefuseRequestedPreview(vm, host);

        if (close)
        {
            vm.Close();
        }
        else
        {
            vm.SetSelection([rows[1]], rows[1]);
        }
        await vm.PendingResolution;

        Assert.Contains("<td>Active</td>", File.ReadAllText(report));
        Assert.Contains("<td>New</td>", File.ReadAllText(report));
    }

    private static async Task<(ClashReviewViewModel Vm, FakeHost Host, string Report)> SelectTwoOpenRowsAsync(TestSupport.TempDirectory temp)
    {
        string report = WritePairedReport(temp.Create(), "two.html", @"C:\Model.rvt", "New");
        File.WriteAllText(report, File.ReadAllText(report).Replace("</table>",
            "<tr><td>Second</td><td>New</td><td>Element ID: 20</td><td>C:\\Model.rvt</td>"
            + "<td>Element ID: 21</td><td>C:\\Model.rvt</td></tr></table>"));
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        Assert.Equal(2, vm.ProjectIssues.Length);
        vm.UpdateProgress();
        host.RaisedRequests.Clear();
        vm.SetSelection(vm.ProjectIssues, vm.ProjectIssues[0]);
        return (vm, host, report);
    }

    private static void RefuseRequestedPreview(ClashReviewViewModel vm, FakeHost host)
    {
        var preview = Assert.IsType<ClashPanePreview>(host.RaisedRequests[^1].Request);
        vm.ApplyUpdate(new ClashPaneUpdate(null, new ClashOpeningPanelState(preview.Issue, false, "запрещено", "Вырезать отверстие",
            false, [], ClashMessageSeverity.Error, Forbidden: true), true));
    }

    [Fact]
    public async Task ZoomedResolvedClashCanBeMadeActiveAgain()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "report.html", @"C:\Model.rvt");
        File.WriteAllText(report, File.ReadAllText(report).Replace("<td>Active</td>", "<td>Resolved</td>"));
        var (vm, host) = await ImportReportsAsync(report);
        ClashIssue issue = Assert.Single(vm.ProjectIssues);
        host.WasZoneZoomedResult = false;
        vm.SetSelection([issue], issue);
        Assert.False(vm.ActiveCommand.CanExecute(null));

        host.WasZoneZoomedResult = true;
        vm.SetSelection([issue], issue);
        Assert.Equal("Сделать активной", vm.ActiveButtonText);
        vm.ActiveCommand.Execute(null);
        await vm.PendingResolution;

        Assert.Contains("<td>Active</td>", File.ReadAllText(report));
        Assert.Equal(ClashStatus.Active, issue.Status);
    }

    [Theory]
    [InlineData("New")]
    [InlineData("Active")]
    [InlineData("Resolved")]
    public async Task ForgottenZoomPreventsChangingActivity(string status)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "report.html", @"C:\Model.rvt");
        File.WriteAllText(report, File.ReadAllText(report).Replace("<td>Active</td>", $"<td>{status}</td>"));
        var (vm, host) = await ImportReportsAsync(report);
        ClashIssue issue = Assert.Single(vm.ProjectIssues);
        host.WasZoneZoomedResult = true;
        vm.SetSelection([issue], issue);
        Assert.True(vm.ActiveCommand.CanExecute(null));

        // The session forgets the zoom without telling the window, so the button is still lit.
        host.WasZoneZoomedResult = false;
        vm.ActiveCommand.Execute(null);
        await vm.PendingResolution;

        Assert.Contains($"<td>{status}</td>", File.ReadAllText(report));
        Assert.False(vm.ActiveCommand.CanExecute(null));
    }

    // Two tests can report the same row: the status goes to the selected row's own test.
    [Fact]
    public async Task ActiveButtonWritesTheSelectedTestOfTwoIdenticalRows()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WriteReport(temp.Create(), "twins.html", ("Clash", ""));
        string table = File.ReadAllText(report);
        static string Title(string name) => $"<table class=\"testSummaryTable\"><tr><td class=\"testName\">{name}</td></tr></table>";
        File.WriteAllText(report, Title("A") + table + Title("B") + table);
        var (vm, _) = await ImportReportsAsync(report);
        ClashIssue second = vm.ProjectIssues[1];
        vm.SetSelection([second], second);

        vm.ActiveCommand.Execute(null);
        await vm.PendingResolution;

        Assert.Equal([ClashStatus.Active, ClashStatus.New],
            ClashReportReader.Read(report).Select(test => Assert.Single(test.Issues).Status));
    }

    // The row-to-test lookup is cached per report: switching reports has to rebuild it.
    [Fact]
    public async Task ActiveButtonWritesTheNewReportAfterSwitching()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WriteReport(directory, "first.html", ("First clash", ""));
        string second = WriteReport(directory, "second.html", ("Second clash", ""));
        var (vm, _) = await ImportReportsAsync(first, second);

        foreach ((int index, string report) in new[] { (0, first), (1, second) })
        {
            vm.SelectedReportIndex = index;
            ClashIssue issue = Assert.Single(vm.ProjectIssues);
            vm.SetSelection([issue], issue);

            vm.ActiveCommand.Execute(null);
            await vm.PendingResolution;

            Assert.Equal(ClashStatus.New, Assert.Single(Assert.Single(ClashReportReader.Read(report)).Issues).Status);
        }
    }

    [Theory]
    [InlineData("Активн.")]
    [InlineData("Исправлено")]
    public async Task ResolveMarksTheWholeMergedClashAsResolved(string outer)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = Path.Combine(temp.Create(), "merged.html");
        var (vm, host) = await ImportMergedRowsAsync(report, outer, "Активн.");
        host.IsReportDocumentActive = true;
        host.CanResolveResult = true;
        ClashIssue issue = Assert.Single(vm.ProjectIssues, row => !row.IsInner);
        vm.SetSelection([issue], issue);

        Assert.True(vm.ResolveCommand.CanExecute(null));
        vm.ResolveCommand.Execute(null);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, issue));
        await vm.PendingResolution;

        Assert.All(vm.ProjectIssues, row => Assert.Equal(ClashStatus.Resolved, row.Status));
        Assert.All(Assert.Single(ClashReportReader.Read(report)).Issues, row => Assert.Equal(ClashStatus.Resolved, row.Status));
        Assert.Contains("<td>Insulation</td><td>Исправлено</td>", File.ReadAllText(report));
        Assert.Contains("<td>Duct</td><td>Исправлено</td>", File.ReadAllText(report));
        Assert.Contains("статус «Исправлено»", vm.StatusText);
        Assert.False(vm.IsListed(issue));
        vm.ShowResolved = true;
        Assert.True(vm.IsListed(issue));
    }

    [Fact]
    public async Task ResolveLeavesAllMergedRowsUnchangedWhenOneRowHasChanged()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = Path.Combine(temp.Create(), "merged.html");
        var (vm, host) = await ImportMergedRowsAsync(report, "New", "New");
        host.IsReportDocumentActive = true;
        host.CanResolveResult = true;
        ClashIssue issue = Assert.Single(vm.ProjectIssues, row => !row.IsInner);
        vm.SetSelection([issue], issue);

        File.WriteAllText(report, File.ReadAllText(report).Replace("<td>Insulation</td>", "<td>Changed</td>"));
        byte[] before = File.ReadAllBytes(report);

        Assert.True(vm.ResolveCommand.CanExecute(null));
        vm.ResolveCommand.Execute(null);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, issue));
        await vm.PendingResolution;

        Assert.Equal(before, File.ReadAllBytes(report));
        Assert.All(vm.ProjectIssues, row => Assert.Equal(ClashStatus.New, row.Status));
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
    }

    // The insulation row is listed and hides the duct row. A row resolved on its own stays resolved;
    // only a clash resolved as a whole is reopened, both rows together.
    [Theory]
    [InlineData("Resolved", "Resolved", "Active", "Active")]
    [InlineData("Resolved", "New", "Resolved", "Active")]
    [InlineData("Resolved", "Active", "Resolved", "New")]
    public async Task ActiveButtonWritesMergedRows(string outer, string inner, string outerAfter, string innerAfter)
    {
        using var temp = new TestSupport.TempDirectory();
        string report = Path.Combine(temp.Create(), "merged.html");
        var (vm, host) = await ImportMergedRowsAsync(report, outer, inner);
        ClashIssue listed = Assert.Single(vm.ProjectIssues, issue => !issue.IsInner);
        host.WasZoneZoomedResult = true;
        vm.SetSelection([listed], listed);

        vm.ActiveCommand.Execute(null);
        await vm.PendingResolution;

        Dictionary<string, ClashStatus> saved = Assert.Single(ClashReportReader.Read(report)).Issues
            .ToDictionary(issue => issue.Name, issue => issue.Status);
        Assert.Equal(Enum.Parse<ClashStatus>(outerAfter), saved["Insulation"]);
        Assert.Equal(Enum.Parse<ClashStatus>(innerAfter), saved["Duct"]);
    }

    // Approved rows are hidden by default, but an undecided duct under an approved insulation row must stay in sight.
    [Theory]
    [InlineData("Approved", "New", true)]
    [InlineData("Approved", "Active", true)]
    [InlineData("Approved", "Approved", false)]
    [InlineData("Approved", "Resolved", false)]
    [InlineData("Resolved", "Resolved", false)]
    public async Task MergedRowIsListedWhileAHiddenLayerIsOpen(string outer, string inner, bool expected)
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, _) = await ImportMergedRowsAsync(Path.Combine(temp.Create(), "merged.html"), outer, inner);
        ClashIssue listed = Assert.Single(vm.ProjectIssues, issue => !issue.IsInner);

        Assert.Equal(expected, vm.IsListed(listed));
    }

    [Fact]
    public async Task ResolvedHiddenLayerDoesNotListAnApprovedRow()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, _) = await ImportMergedRowsAsync(Path.Combine(temp.Create(), "merged.html"), "Approved", "Resolved");
        vm.ShowResolved = true;

        Assert.False(vm.IsListed(Assert.Single(vm.ProjectIssues, issue => !issue.IsInner)));
    }

    // The row's status is its first unresolved layer (Approved); the open layer after it must still count.
    [Fact]
    public async Task MergedRowIsListedWhenOnlyALaterHiddenLayerIsOpen()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, _) = await ImportMergedRowsAsync(Path.Combine(temp.Create(), "merged.html"), "Resolved", "Approved", lining: "New");
        ClashIssue listed = Assert.Single(vm.ProjectIssues, issue => !issue.IsInner);

        Assert.Equal(ClashStatus.Approved, listed.Status);
        Assert.True(vm.IsListed(listed));
    }

    [Fact]
    public async Task WallGroupFilterHidesAMergedRowWithAnOpenLayer()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, _) = await ImportMergedRowsAsync(Path.Combine(temp.Create(), "merged.html"), "Approved", "New");
        ClashIssue listed = Assert.Single(vm.ProjectIssues, issue => !issue.IsInner);
        listed.WallGroup = ClashWallGroup.Skip;
        Assert.True(vm.IsListed(listed));

        vm.ShowWallSkip = false;

        Assert.False(vm.IsListed(listed));
    }

    [Fact]
    public async Task RowWithAnUnrecognizedStatusIsAlwaysListed()
    {
        using var temp = new TestSupport.TempDirectory();
        var (vm, _) = await ImportMergedRowsAsync(Path.Combine(temp.Create(), "merged.html"), "Черновик", "Resolved");
        vm.ShowNew = vm.ShowActive = vm.ShowReviewed = vm.ShowApproved = vm.ShowResolved = false;

        ClashIssue listed = Assert.Single(vm.ProjectIssues, issue => !issue.IsInner);
        Assert.Equal(ClashStatus.Unknown, listed.Status);
        Assert.True(vm.IsListed(listed));
    }

    // The insulation row (outer) hides the duct row (inner) and the optional lining row of the same wall.
    private static async Task<(ClashReviewViewModel Vm, FakeHost Host)> ImportMergedRowsAsync(
        string report, string outer, string inner, string? lining = null)
    {
        static string Row(string name, string status, int service) =>
            $"<tr><td>{name}</td><td>{status}</td>"
            + @"<td class=""item1Content"">Element ID: 10</td><td class=""item1Content"">C:\Model.rvt</td>"
            + $@"<td class=""item2Content"">Element ID: {service}</td><td class=""item2Content"">C:\Model.rvt</td></tr>";
        File.WriteAllText(report,
            "<table class=\"mainTable\"><tr class=\"headerRow\"><td>Clash Name</td><td>Status</td>"
            + "<td class=\"item1Header\">Item ID</td><td class=\"item1Header\">Path</td>"
            + "<td class=\"item2Header\">Item ID</td><td class=\"item2Header\">Path</td></tr>"
            + Row("Duct", inner, 20) + Row("Insulation", outer, 21)
            + (lining is null ? "" : Row("Lining", lining, 22)) + "</table>");
        var (vm, host) = await ImportReportsAsync(report);
        ClashIssue.MergeLayers(vm.ProjectIssues, item => item.Id switch
        {
            21 => (20L, ClashLayer.Insulation),
            22 => (20L, ClashLayer.Lining),
            _ => null,
        });
        return (vm, host);
    }

    [Fact]
    public async Task GroupingResultIsCachedPerReportFile()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string first = WriteReport(directory, "first.html", ("First clash", ""));
            string second = WriteReport(directory, "second.html", ("Second clash", ""));
            var (vm, host) = await ImportReportsAsync(first, second);
            host.IsReportDocumentActive = true;

            Assert.False(vm.HasListPlacement);
            host.RaiseListPlacementCompleted(host.GroupedTests[0]);
            Assert.True(vm.HasListPlacement);

            vm.SelectedReportIndex = 1;
            Assert.False(vm.HasListPlacement);
            Assert.Equal(2, host.GroupedTests.Count);
            host.RaiseListPlacementCompleted(host.GroupedTests[1]);
            Assert.True(vm.HasListPlacement);

            vm.SelectedReportIndex = 0;
            Assert.True(vm.HasListPlacement);
            Assert.Equal(2, host.GroupedTests.Count);
            Assert.Same(host.GroupedTests[0], host.LastWallScanScope!.Tests);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void BusyUiCoversEveryViewRequestUntilTheQueueDrains()
    {
        var (vm, host) = Create();
        var issue = Issue("A");
        var settings = new ClashOpeningSettings();
        ClashPaneRequest[] requests =
        [
            new ClashPaneFocus(issue, "report.html", settings),
            new ClashPanePreview(issue, settings),
            new ClashPaneExecute([issue], settings),
            new ClashPaneExecute([issue], settings) { ResolveOnly = true },
            new ClashPaneLoadLinks([], "report.html", "summary"),
            new ClashPaneClearHighlight(),
        ];

        foreach (var request in requests)
        {
            host.QueuedRequest = request;
            host.IsRequestQueued = true;
            vm.UpdateProgress();
            Assert.True(vm.ProgressActive);
            Assert.NotEmpty(vm.ProgressText);
            host.QueuedRequest = null;
            host.IsRequestQueued = false;
            vm.UpdateProgress();
            Assert.False(vm.ProgressActive);
        }
    }

    [Fact]
    public async Task BusyUiStartsOnReportSwitchAndStaysLockedThroughRegrouping()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WriteReport(directory, "first.html", ("First", ""));
        string second = WriteReport(directory, "second.html", ("Second", ""));
        var (vm, host) = await ImportReportsAsync(first, second);
        host.IsGroupingPending = true;
        vm.SelectedReportIndex = 1;
        Assert.True(vm.ProgressActive);

        host.IsGroupingPending = false;
        vm.UpdateProgress();
        Assert.False(vm.ProgressActive);
        host.IsReportDocumentValid = true;
        host.IsGroupingPending = true;
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false) { RegroupList = true });
        Assert.True(vm.ProgressActive);

        host.IsGroupingPending = false;
        vm.UpdateProgress();
        Assert.False(vm.ProgressActive);
    }
    [Fact]
    public void ProgressNamesTheQueuedLinkLoad()
    {
        var (vm, host) = Create();

        host.QueuedRequest = new ClashPaneLoadLinks(Array.Empty<ClashElement[]>(), "report.html", "summary");
        vm.UpdateProgress();
        Assert.True(vm.ProgressActive);
        Assert.Equal("Загрузка связей секции…", vm.ProgressText);

        host.QueuedRequest = new ClashPaneLoadLinks([[new ClashElement(1, "AR")]], "report.html", "summary");
        vm.UpdateProgress();
        Assert.True(vm.ProgressActive);
        Assert.Equal("Обновление связей: 1…", vm.ProgressText);
    }

    private static string WritePairedReport(string directory, string name, string secondPath, string status = "Active")
    {
        string path = Path.Combine(directory, name);
        File.WriteAllText(path,
            "<table class=\"mainTable\">"
            + "<tr class=\"headerRow\"><td>Clash Name</td><td>Status</td>"
            + "<td class=\"item1Header\">Item ID</td><td class=\"item1Header\">Path</td>"
            + "<td class=\"item2Header\">Item ID</td><td class=\"item2Header\">Path</td></tr>"
            + $"<tr><td>Clash</td><td>{status}</td>"
            + @"<td class=""item1Content"">Element ID: 10</td><td class=""item1Content"">C:\Model.rvt</td>"
            + $"<td class=\"item2Content\">Element ID: 11</td><td class=\"item2Content\">{secondPath}</td></tr></table>");
        return path;
    }

    [Fact]
    public async Task ElementTypeRuleFromTheReportPathChangesOnlyItsOwnClashes()
    {
        using var temp = new TestSupport.TempDirectory();
        const string family = "Файл &gt; OV.nwc &gt; Трубы &gt; Трубопровод &gt; ";
        string directory = temp.Create();
        string steel = WritePairedReport(directory, "steel.html", family + "Сталь &gt; Трубопровод", "New");
        string plastic = WritePairedReport(directory, "plastic.html", family + "Пластик &gt; Трубопровод", "New");
        var (vm, host) = await ImportReportsAsync(steel, plastic);
        host.IsReportDocumentActive = true;
        ClashWallScanSnapshot scan = ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "СЖМ-1")]);
        var pipe = new ClashGroupKey(ClashHostKind.Wall, "СЖМ", "Сталь");
        vm.ApplyWallGroupSettings(new ClashWallGroupSettings(["СЖМ"])
            .WithGroup(pipe, ClashWallGroup.Skip)
            .WithGroup(pipe with { ElementType = "Пластик" }, ClashWallGroup.Cut));

        foreach ((int index, string type, ClashWallGroup expected) in new[] { (0, "Сталь", ClashWallGroup.Skip), (1, "Пластик", ClashWallGroup.Cut) })
        {
            vm.SelectedReportIndex = index;
            host.RaiseWallScanCompleted(scan with { SourceTests = host.GroupedTests.Last() });

            Assert.Equal(1, vm.CountReportWallClashes()![pipe with { ElementType = type }]);
            Assert.Equal(expected, Assert.Single(vm.ProjectIssues).WallGroup);
        }
    }

    [Fact]
    public async Task ImportAndComboboxSwitchesSyncLinksOnEverySelection()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string withAr = WritePairedReport(directory, "ar.html", @"Файл &gt; AR.rvt &gt; Стены");
        string localOnly = WritePairedReport(directory, "local.html", @"C:\Model.rvt");
        string withKr = WritePairedReport(directory, "kr.html", @"Файл &gt; KR.rvt &gt; Колонны");
        var (vm, host) = Create();
        host.IsImportDocumentValid = true;
        host.IsReportDocumentActive = true;

        await vm.ReadReportsAsync([withAr, localOnly, withKr]);

        ClashPaneLoadLinks initial = Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request);
        Assert.Equal(withAr, initial.ReportPath);
        Assert.Equal(["AR"], initial.Links.Select(group => group[0].SourceModel));

        vm.SelectedReportIndex = 1;
        ClashPaneLoadLinks toLocal = Assert.IsType<ClashPaneLoadLinks>(host.RaisedRequests[^1].Request);
        Assert.Equal(localOnly, toLocal.ReportPath);
        Assert.Empty(toLocal.Links);

        vm.SelectedReportIndex = 2;
        ClashPaneLoadLinks toKr = Assert.IsType<ClashPaneLoadLinks>(host.RaisedRequests[^1].Request);
        Assert.Equal(withKr, toKr.ReportPath);
        Assert.Equal(["KR"], toKr.Links.Select(group => group[0].SourceModel));

        // Returning to a previously visited report re-runs link sync for AR.
        vm.SelectedReportIndex = 0;
        ClashPaneLoadLinks backToAr = Assert.IsType<ClashPaneLoadLinks>(host.RaisedRequests[^1].Request);
        Assert.Equal(withAr, backToAr.ReportPath);
        Assert.Equal(["AR"], backToAr.Links.Select(group => group[0].SourceModel));
    }

    [Fact]
    public async Task UnloadingCurrentReportSyncsLinksForReplacementReport()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string withAr = WritePairedReport(directory, "ar.html", @"Файл &gt; AR.rvt &gt; Стены");
        string withKr = WritePairedReport(directory, "kr.html", @"Файл &gt; KR.rvt &gt; Колонны");
        var (vm, host) = Create();
        host.IsImportDocumentValid = true;
        host.IsReportDocumentActive = true;

        await vm.ReadReportsAsync([withAr, withKr]);
        host.RaisedRequests.Clear();

        vm.OpenReportCommand.Execute(null);

        ClashPaneLoadLinks replacement = Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request);
        Assert.Equal(withKr, replacement.ReportPath);
        Assert.Equal(["KR"], replacement.Links.Select(group => group[0].SourceModel));
    }

    [Fact]
    public async Task SwitchingReportsSupersedesPendingOpeningPreviewForLinkSync()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WritePairedReport(directory, "first.html", @"Файл &gt; AR.rvt &gt; Стены");
        string second = WritePairedReport(directory, "second.html", @"Файл &gt; KR.rvt &gt; Колонны");
        var (vm, host) = Create();
        host.IsImportDocumentValid = true;
        host.IsReportDocumentActive = true;

        await vm.ReadReportsAsync([first, second]);
        host.RaisedRequests.Clear();

        host.IsRequestQueued = true;
        host.CanSupersedePending = true;
        vm.SelectedReportIndex = 1;

        (ClashPaneRequest request, bool allowSupersede) = Assert.Single(host.RaisedRequests);
        ClashPaneLoadLinks loadLinks = Assert.IsType<ClashPaneLoadLinks>(request);
        Assert.Equal(second, loadLinks.ReportPath);
        Assert.True(allowSupersede);
    }

    [Fact]
    public async Task ReportChosenWhileRevitIsBusyLoadsItsLinksOnceItIsFree()
    {
        using var temp = new TestSupport.TempDirectory();
        string directory = temp.Create();
        string first = WritePairedReport(directory, "first.html", @"Файл &gt; AR.rvt &gt; Стены");
        string second = WritePairedReport(directory, "second.html", @"Файл &gt; KR.rvt &gt; Колонны");
        var (vm, host) = Create();
        host.IsImportDocumentValid = true;
        host.IsReportDocumentActive = true;
        await vm.ReadReportsAsync([first, second]);
        host.RaisedRequests.Clear();

        host.IsRequestQueued = true;
        vm.SelectedReportIndex = 1;
        vm.UpdateProgress();
        Assert.Empty(host.RaisedRequests);

        host.IsRequestQueued = false;
        vm.UpdateProgress();
        vm.UpdateProgress();

        Assert.Equal(second, Assert.IsType<ClashPaneLoadLinks>(Assert.Single(host.RaisedRequests).Request).ReportPath);
    }

    [Fact]
    public void ProgressIsIdleWithoutQueuedWork()
    {
        var (vm, _) = Create();

        vm.UpdateProgress();

        Assert.False(vm.ProgressActive);
        Assert.Equal("", vm.ProgressText);
    }

    [Fact]
    public async Task ListPlacementAndFilterChangesRecomputeGroupLevelsForListedIssues()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string report = Path.Combine(directory, "report.html");
            File.WriteAllText(report,
                """
                <table class="mainTable">
                    <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
                    <tr><td>Resolved lower</td><td>Resolved</td><td>Element ID: 10</td></tr>
                    <tr><td>Active upper</td><td>Active</td><td>Element ID: 11</td></tr>
                </table>
                """);
            var (vm, host) = await ImportReportsAsync(report);
            var floor1 = new ClashListLevel("Этаж 1", 0);
            var floor3 = new ClashListLevel("Этаж 3", 20);
            vm.ProjectIssues[0].ListPlacement = new ClashListPlacement(floor1, "Система: В1");
            vm.ProjectIssues[1].ListPlacement = new ClashListPlacement(floor3, "Система: В1");

            host.RaiseListPlacementCompleted(host.GroupedTests[0]);

            Assert.Equal(floor3, vm.ProjectIssues[1].ListPlacement.GroupLevel);

            vm.ShowResolved = true;

            Assert.Equal(floor1, vm.ProjectIssues[0].ListPlacement.GroupLevel);
            Assert.Equal(floor1, vm.ProjectIssues[1].ListPlacement.GroupLevel);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task SwitchingBackToAlreadyGroupedReportRecomputesGroupLevels()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string first = Path.Combine(directory, "first.html");
            File.WriteAllText(first,
                """
                <table class="mainTable">
                    <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
                    <tr><td>Resolved lower</td><td>Resolved</td><td>Element ID: 10</td></tr>
                    <tr><td>Active upper</td><td>Active</td><td>Element ID: 11</td></tr>
                </table>
                """);
            string second = WriteReport(directory, "second.html", ("Second clash", ""));
            var (vm, host) = await ImportReportsAsync(first, second);
            var floor1 = new ClashListLevel("Этаж 1", 0);
            var floor3 = new ClashListLevel("Этаж 3", 20);
            ClashIssue[] firstIssues = vm.ProjectIssues;
            firstIssues[0].ListPlacement = new ClashListPlacement(floor1, "Система: В1");
            firstIssues[1].ListPlacement = new ClashListPlacement(floor3, "Система: В1");
            host.RaiseListPlacementCompleted(host.GroupedTests[0]);
            Assert.Equal(floor3, firstIssues[1].ListPlacement.GroupLevel);

            vm.SelectedReportIndex = 1;
            vm.ShowResolved = true;
            ClashListLevel? observedGroupLevel = null;
            vm.ProjectIssuesChanged += () => observedGroupLevel = vm.ProjectIssues[1].ListPlacement.GroupLevel;

            vm.SelectedReportIndex = 0;

            Assert.Equal(floor1, observedGroupLevel);
            Assert.Equal(floor1, firstIssues[1].ListPlacement.GroupLevel);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task WallScanClassifiesIssuesUpdatesSummaryAndAppliesSavedSettings()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string report = Path.Combine(directory, "walls.html");
            File.WriteAllText(report,
                """
                <table class="mainTable">
                    <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
                    <tr><td>WallCut</td><td>New</td><td>Element ID: 10</td></tr>
                    <tr><td>WallSkip</td><td>New</td><td>Element ID: 11</td></tr>
                    <tr><td>WallManual</td><td>New</td><td>Element ID: 12</td></tr>
                    <tr><td>NotWall</td><td>New</td><td>Element ID: 99</td></tr>
                </table>
                """);
            var (vm, host) = await ImportReportsAsync(report);
            host.IsReportDocumentActive = true;

            ClashWallScanSnapshot snapshot = ClashWallScanSnapshot.Build("Model",
            [
                (10, ClashHostKind.Wall, "СЖМ - 200"),
                (11, ClashHostKind.Wall, "cwv-150"),
                (12, ClashHostKind.Wall, "ГКЛ-75"),
            ]);
            vm.ApplyWallGroupSettings(new ClashWallGroupSettings(["СЖМ"], ["CWV"]));
            host.RaiseWallScanCompleted(snapshot with { SourceTests = host.GroupedTests[0] });

            Assert.True(vm.HasWallClashes);
            Assert.True(vm.HasUnassignedWallPrefixes);
            Assert.Equal("Авто: 1 · Пропустить: 1 · Вручную: 1", vm.WallGroupsSummaryText);
            Assert.Equal(ClashWallGroup.Cut, vm.ProjectIssues[0].WallGroup);
            Assert.Equal(ClashWallGroup.Skip, vm.ProjectIssues[1].WallGroup);
            Assert.Equal(ClashWallGroup.Manual, vm.ProjectIssues[2].WallGroup);
            Assert.Equal(ClashWallGroup.None, vm.ProjectIssues[3].WallGroup);

            vm.ApplyWallGroupSettings(new ClashWallGroupSettings(["СЖМ", "ГКЛ"], ["CWV"]));
            Assert.Equal(2, host.SavedWallGroups.Count);
            Assert.False(vm.HasUnassignedWallPrefixes);
            Assert.Equal("Авто: 2 · Пропустить: 1 · Вручную: 0", vm.WallGroupsSummaryText);
            Assert.Equal(ClashWallGroup.Cut, vm.ProjectIssues[2].WallGroup);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task WallGroupFiltersHideOnlyMatchingWallClashesAndUpdateCount()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string report = Path.Combine(directory, "wall-filter.html");
            File.WriteAllText(report,
                """
                <table class="mainTable">
                    <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
                    <tr><td>WallCut</td><td>New</td><td>Element ID: 10</td></tr>
                    <tr><td>WallSkip</td><td>New</td><td>Element ID: 11</td></tr>
                    <tr><td>WallManual</td><td>Active</td><td>Element ID: 12</td></tr>
                    <tr><td>NotWall</td><td>New</td><td>Element ID: 99</td></tr>
                </table>
                """);
            var (vm, host) = await ImportReportsAsync(report);
            host.IsReportDocumentActive = true;
            vm.ApplyWallGroupSettings(new ClashWallGroupSettings(["СЖМ"], ["CWV"]));
            host.RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model",
            [
                (10, ClashHostKind.Wall, "СЖМ - 200"),
                (11, ClashHostKind.Wall, "CWV - 100"),
                (12, ClashHostKind.Wall, "ГКЛ - 50"),
            ]) with { SourceTests = host.GroupedTests[0] });

            vm.ShowWallSkip = false;
            Assert.True(vm.IsListed(vm.ProjectIssues[0]));
            Assert.False(vm.IsListed(vm.ProjectIssues[1]));
            Assert.True(vm.IsListed(vm.ProjectIssues[2]));
            Assert.True(vm.IsListed(vm.ProjectIssues[3]));
            Assert.Equal("Нерешённых: 4 из 4 · в списке: 3", vm.IssueCountText);

            vm.ShowNew = false;
            Assert.False(vm.IsListed(vm.ProjectIssues[0]));
            Assert.False(vm.IsListed(vm.ProjectIssues[1]));
            Assert.True(vm.IsListed(vm.ProjectIssues[2]));
            Assert.False(vm.IsListed(vm.ProjectIssues[3]));
            Assert.Equal("Нерешённых: 4 из 4 · в списке: 1", vm.IssueCountText);

            vm.ShowWallSkip = true;
            Assert.False(vm.IsListed(vm.ProjectIssues[1]));
            vm.ShowNew = true;
            Assert.True(vm.IsListed(vm.ProjectIssues[1]));
            Assert.Equal("Нерешённых: 4 из 4 · в списке: 4", vm.IssueCountText);

            vm.ShowWallSkip = false;
            vm.ShowWallCut = false;
            vm.ShowWallManual = false;
            Assert.False(vm.IsListed(vm.ProjectIssues[0]));
            Assert.False(vm.IsListed(vm.ProjectIssues[2]));
            Assert.True(vm.IsListed(vm.ProjectIssues[3]));
            Assert.Equal("Нерешённых: 4 из 4 · в списке: 1", vm.IssueCountText);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void OpeningGroupsWithoutReportDoesNotQueueAnEmptyScan()
    {
        var (vm, host) = Create();
        host.HasActiveDocument = true;
        Assert.False(vm.RequestWallScan());
        Assert.Equal(0, host.WallScanRequests);
        Assert.Null(vm.CountReportWallClashes());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReturningToLocalReportRequiresFreshMarksBeforeAutoFix(bool scanAccepted)
    {
        using var temp = new TempDirectory();
        string directory = temp.Create();
        string first = WritePairedReport(directory, "first.html", @"C:\Model.rvt", "New");
        string second = WritePairedReport(directory, "second.html", @"C:\Model.rvt", "New");
        var (vm, host) = Create();
        host.HasActiveDocument = true;
        host.IsImportDocumentValid = true;
        host.IsReportDocumentActive = true;
        host.IsReportDocumentValid = true;
        host.IsReportDocumentEditable = true;
        host.ConfirmAutoFixResult = false;
        vm.ApplyWallGroupSettings(new ClashWallGroupSettings(["А"], ["Б"]));

        await vm.ReadReportsAsync([first, second]);
        var firstTests = Assert.Single(host.GroupedTests);
        host.RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "А-1")]) with
        {
            SourceTests = firstTests,
            IncludesListPlacement = true,
        });
        Assert.Equal(ClashWallGroup.Cut, Assert.Single(vm.ProjectIssues).WallGroup);

        vm.SelectedReportIndex = 1;
        host.RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "Б-1")]) with
        {
            SourceTests = host.GroupedTests[1],
            IncludesListPlacement = true,
        });

        host.TryRaiseWallScanResult = scanAccepted;
        vm.SelectedReportIndex = 0;
        Assert.Equal(2, host.GroupedTests.Count);
        Assert.Same(firstTests, host.LastWallScanScope!.Tests);
        Assert.Empty(Assert.IsType<ClashPaneLoadLinks>(host.RaisedRequests[^1].Request).Links);
        Assert.Equal(ClashWallGroup.Cut, Assert.Single(vm.ProjectIssues).WallGroup);

        // A queued refresh and a failed refresh must both prevent the stale Cut group from being used.
        host.IsWallScanPending = scanAccepted;
        vm.AutoFixCommand.Execute(null);
        Assert.Null(host.LastConfirmedAutoFixPlan);
        host.IsWallScanPending = false;
        host.RaiseWallScanCompleted(null);
        vm.AutoFixCommand.Execute(null);
        Assert.Null(host.LastConfirmedAutoFixPlan);

        host.TryRaiseWallScanResult = true;
        vm.RequestWallScan();
        host.RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "Б-1")]) with { SourceTests = firstTests });
        Assert.Equal(ClashWallGroup.Skip, Assert.Single(vm.ProjectIssues).WallGroup);
        vm.AutoFixCommand.Execute(null);
        Assert.Null(host.LastConfirmedAutoFixPlan);
        Assert.Contains("Исправлять нечего", vm.StatusText);

        vm.RequestWallScan();
        host.RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "А-1")]) with { SourceTests = firstTests });
        vm.AutoFixCommand.Execute(null);
        Assert.Single(host.LastConfirmedAutoFixPlan!.Candidates);
    }

    [Fact]
    public async Task LateScanAfterReportReplacementCannotChangeGroups()
    {
        using var temp = new TempDirectory();
        string directory = temp.Create();
        var (vm, host) = await ImportReportsAsync(WriteReport(directory, "old.html", ("Old", "")));
        host.IsReportDocumentActive = true;
        var oldScan = ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "А-1")]) with
        {
            SourceTests = host.GroupedTests[0],
            IncludesListPlacement = true,
        };
        await vm.ReadReportsAsync([WriteReport(directory, "new.html", ("New", ""))]);
        Assert.Equal("New", Assert.Single(vm.ProjectIssues).Name);
        host.RaiseWallScanCompleted(oldScan);
        Assert.False(vm.HasListPlacement);
        Assert.Null(vm.LastWallScan);
        Assert.Empty(vm.CountReportWallClashes()!);
    }

    [Fact]
    public async Task RequestWallScanQueuesScanAndReportsAcceptance()
    {
        using var temp = new TempDirectory();
        var (vm, host) = await ImportReportsAsync(WriteReport(temp.Create(), "scan.html", ("First", "")));
        host.IsReportDocumentActive = true;
        host.HasActiveDocument = true;

        host.TryRaiseWallScanResult = false;
        Assert.False(vm.RequestWallScan());

        host.TryRaiseWallScanResult = true;
        Assert.True(vm.RequestWallScan());
        Assert.Equal(2, host.WallScanRequests);

        host.IsWallScanPending = true;
        vm.UpdateProgress();
        Assert.True(vm.ProgressActive);
        Assert.Equal("Сканирование стен и перекрытий…", vm.ProgressText);
    }

    [Fact]
    public void SymbolChoiceShowsTargetKindAndDisabledHint()
    {
        var (vm, host) = Create();
        host.IsReportDocumentEditable = true;
        ClashIssue issue = Issue("A");

        Assert.Equal("Тип семейства", vm.SymbolChoiceLabel);
        Assert.False(vm.SymbolChoiceEnabled);
        Assert.Contains("коллизию", vm.SymbolChoiceToolTip);

        vm.SetSelection([issue], issue);
        vm.ApplyUpdate(new ClashPaneUpdate(null,
            new ClashOpeningPanelState(issue, IsWall: true, "Стена", "Создать задание", true, ["Тип А"]),
            UpdateOpeningPreview: true));
        Assert.True(vm.SymbolChoiceEnabled);
        Assert.Equal("Тип семейства (стена)", vm.SymbolChoiceLabel);

        vm.ApplyUpdate(new ClashPaneUpdate(null,
            new ClashOpeningPanelState(issue, IsWall: false, "Перекрытие", "Создать задание", true, ["Тип Б"]),
            UpdateOpeningPreview: true));
        Assert.Equal("Тип семейства (перекрытие)", vm.SymbolChoiceLabel);
    }

    [Fact]
    public async Task FloorScanClassifiesIndependentlyFromWallsAndFiltersFloorClashes()
    {
        using var temp = new TempDirectory();
        string report = Path.Combine(temp.Create(), "floors-only.html");
        File.WriteAllText(report,
            """
            <table class="mainTable">
                <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
                <tr><td>FloorCut</td><td>New</td><td>Element ID: 20</td></tr>
                <tr><td>FloorSkip</td><td>New</td><td>Element ID: 21</td></tr>
            </table>
            """);
        var (vm, host) = await ImportReportsAsync(report);
        host.IsReportDocumentActive = true;

        // Same prefix "ПМ" is Skip for walls, Cut for floors.
        vm.ApplyWallGroupSettings(new ClashWallGroupSettings(
            skipPrefixes: ["ПМ"],
            floorCutPrefixes: ["ПМ"],
            floorSkipPrefixes: ["ГКЛ"]));
        host.RaiseWallScanCompleted(ClashWallScanSnapshot.Build("Model",
        [
            (20, ClashHostKind.Floor, "ПМ-200"),
            (21, ClashHostKind.Floor, "ГКЛ-120"),
        ]) with { SourceTests = host.GroupedTests[0] });

        Assert.True(vm.HasWallClashes);
        Assert.Equal(ClashHostKind.Floor, vm.ProjectIssues[0].HostKind);
        Assert.Equal(ClashWallGroup.Cut, vm.ProjectIssues[0].WallGroup);
        Assert.Equal("Префикс перекрытия: ПМ → Авто", vm.ProjectIssues[0].WallGroupToolTip);
        Assert.Equal(ClashWallGroup.Skip, vm.ProjectIssues[1].WallGroup);
        Assert.Equal("Авто: 1 · Пропустить: 1 · Вручную: 0", vm.WallGroupsSummaryText);

        vm.ShowWallSkip = false;
        Assert.True(vm.IsListed(vm.ProjectIssues[0]));
        Assert.False(vm.IsListed(vm.ProjectIssues[1]));
        Assert.Equal("Нерешённых: 2 из 2 · в списке: 1", vm.IssueCountText);
    }

    [Fact]
    public async Task WallScanFromOtherActiveDocumentDoesNotMixReportClashesOrOverwriteReportSummary()
    {
        string directory = Directory.CreateTempSubdirectory("clashworks-vm").FullName;
        try
        {
            string report = Path.Combine(directory, "model-a.html");
            File.WriteAllText(report,
                """
                <table class="mainTable">
                    <tr class="headerRow"><td>Clash Name</td><td>Status</td><td>Item ID</td></tr>
                    <tr><td>WallCut</td><td>New</td><td>Element ID: 10</td></tr>
                <tr><td>Second</td><td>New</td><td>Element ID: 10</td></tr>
                </table>
                """);
            var (vm, host) = await ImportReportsAsync(report);
            host.IsReportDocumentActive = true;
            vm.ApplyWallGroupSettings(new ClashWallGroupSettings(["СЖМ"], ["CWV"]));
            ClashWallScanSnapshot modelAScan = ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, "СЖМ - 200")]) with { SourceTests = host.GroupedTests[0] };
            host.RaiseWallScanCompleted(modelAScan);

            Assert.Equal("Авто: 2 · Пропустить: 0 · Вручную: 0", vm.WallGroupsSummaryText);
            Assert.NotNull(vm.CountReportWallClashes());

            // Switch to Model B while Model A's report remains loaded.
            host.IsReportDocumentActive = false;
            Assert.Null(vm.CountReportWallClashes());
            Assert.Null(vm.InitialWallScanForWindow);
            vm.RequestWallScan();
            Assert.Equal(0, host.WallScanRequests);

            ClashWallScanSnapshot? updatedScan = null;
            IReadOnlyDictionary<ClashGroupKey, int>? updatedCounts =
                new Dictionary<ClashGroupKey, int> { [new(ClashHostKind.Wall, "DUMMY")] = 99 };
            vm.WallScanUpdated += (scan, counts, _) =>
            {
                updatedScan = scan;
                updatedCounts = counts;
            };

            ClashWallScanSnapshot modelBScan = ClashWallScanSnapshot.Build("OtherModel", [(50, ClashHostKind.Wall, "ГКЛ - 75")]);
            host.RaiseWallScanCompleted(modelBScan);

            Assert.Null(updatedScan);
            Assert.Null(updatedCounts);
            host.IsReportDocumentActive = true;
            host.RaiseWallScanCompleted(modelBScan);
            Assert.Same(modelAScan, updatedScan);
            Assert.Equal(2, updatedCounts![new ClashGroupKey(ClashHostKind.Wall, "СЖМ")]);
            Assert.Same(modelAScan, vm.LastWallScan);
            Assert.Equal("Авто: 2 · Пропустить: 0 · Вручную: 0", vm.WallGroupsSummaryText);
            Assert.Equal(ClashWallGroup.Cut, vm.ProjectIssues[0].WallGroup);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void ApplyWallScanAfterCloseDoesNotNotifyOrUpdateProgress()
    {
        var (vm, _) = Create();
        int propertyChanges = 0;
        int wallScanEvents = 0;
        vm.PropertyChanged += (_, _) => propertyChanges++;
        vm.WallScanUpdated += (_, _, _) => wallScanEvents++;

        vm.Close();
        vm.ApplyWallScan(null);
        vm.RequestWallScan();

        Assert.Equal(0, propertyChanges);
        Assert.Equal(0, wallScanEvents);
    }

    [Fact]
    public void CustomFilterIndicatorsReflectNonDefaultFilters()
    {
        var (vm, _) = Create();

        Assert.False(vm.HasCustomStatusFilter);
        Assert.False(vm.HasCustomWallGroupFilter);

        vm.ShowResolved = true;
        Assert.True(vm.HasCustomStatusFilter);
        Assert.False(vm.HasCustomWallGroupFilter);

        vm.ShowResolved = false;
        Assert.False(vm.HasCustomStatusFilter);

        vm.ShowWallManual = false;
        Assert.True(vm.HasCustomWallGroupFilter);
        Assert.False(vm.HasCustomStatusFilter);

        vm.ShowWallManual = true;
        Assert.False(vm.HasCustomWallGroupFilter);
    }

    [Fact]
    public void ResetSettingsCommandRestoresDefaultsAndClearsError()
    {
        var custom = new ClashOpeningSettings(PipeClearanceMm: 80, LocalHostMode: ClashOpeningMode.Task, AutoFixMarkResolved: false);
        var host = new FakeHost();
        var vm = new ClashReviewViewModel(host, custom, NullLogger.Instance);

        vm.PipeClearanceText = "99999";
        vm.CommitSettingsCommand.Execute(null);
        Assert.True(vm.HasSettingsError);
        Assert.True(vm.ResetSettingsCommand.CanExecute(null));

        vm.ResetSettingsCommand.Execute(null);

        Assert.False(vm.HasSettingsError);
        Assert.Equal("50", vm.PipeClearanceText);
        Assert.Equal(0, vm.LocalHostModeIndex);
        Assert.True(vm.AutoFixMarkResolved);
        Assert.Equal(new ClashOpeningSettings(), Assert.Single(host.Saved));
        Assert.False(vm.ResetSettingsCommand.CanExecute(null));
    }

    [Fact]
    public async Task PointFocusUnavailablePreviewKeepsStatusAndSkipsPreviewRetry()
    {
        using var temp = new TestSupport.TempDirectory();
        string report = WritePairedReport(temp.Create(), "first.html", "Файл &gt; AR.rvt &gt; Стены");
        var (vm, host) = Create();
        host.IsImportDocumentValid = host.IsReportDocumentActive = host.IsReportDocumentEditable = true;
        await vm.ReadReportsAsync([report]);
        host.RaisedRequests.Clear();

        var issue = new ClashIssue("К1", "", ClashStatus.New, "", new ClashElement(10, "Model"), new ClashElement(20, "AR"), null);
        vm.SetSelection([issue], issue);
        host.RaisedRequests.Clear();

        const string status = "К1 · по точке конфликта (в модели не найден, в связи: 1)";
        const string unavailable = "Элемент 1 (ID 10) не найден, возможно удалён.";
        var preview = new ClashOpeningPanelState(issue, false, unavailable, "Создать задание", false, [], ClashMessageSeverity.Warning);

        vm.ApplyUpdate(new ClashPaneUpdate(status, preview, true) { Severity = ClashMessageSeverity.Warning });

        Assert.Equal(status, vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
        Assert.Equal(unavailable, vm.OpeningSummaryText);
        Assert.True(vm.OpeningSummaryVisible);
        Assert.False(vm.OpeningCommand.CanExecute(null));
        Assert.Empty(host.RaisedRequests);
    }
}
