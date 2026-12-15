using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace ClashWorksModule.Tests;

// A host without Revit or WPF: it records what the view model asks for and runs posted work at once.
internal sealed class FakeHost : IClashReviewHost
{
    public event Action<ClashPaneUpdate>? FocusUpdated;
    public event Action<IReadOnlyList<ClashTest>>? ListPlacementCompleted;
    public event Action<ClashPaneRequest, ClashElement[], string?[]>? LinkSearchRequested;
    public event Action? ActiveDocumentChanged;

    public bool HasActiveDocument { get; set; }
    public bool IsReportDocumentActive { get; set; }
    public bool IsReportDocumentValid { get; set; }
    public bool IsReportDocumentEditable { get; set; }
    public bool IsImportDocumentValid { get; set; }
    public bool IsRequestQueued { get; set; }
    public bool CanSupersedePending { get; set; }
    public bool IsGroupingPending { get; set; }
    public bool HasPendingRestore { get; set; }
    public ClashPaneRequest? QueuedRequest { get; set; }
    public bool CanResolveResult { get; set; }
    public List<ClashOpeningSettings> Saved { get; } = [];

    public bool CanResolve(ClashIssue issue) => CanResolveResult;
    public string? PickReportFile() => null;
    public void BeginImport() { }
    public int BindReportCalls { get; private set; }
    public void BindReport() => BindReportCalls++;
    public (string ModelName, string ModelPath, string? CentralPath) ImportProjectKey() => ("Model", @"C:\Model.rvt", null);
    public void OpenLog(ClashDocumentRole role) { }
    public bool TryRaise(ClashPaneRequest request, bool allowSupersedePreview) => true;
    public bool TryRaiseGrouping(IReadOnlyList<ClashTest> tests, (string ModelName, string ModelPath, string? CentralPath) projectKey) => true;
    public bool TryResolve(ClashIssue issue, Func<bool> save) => true;
    public void ForgetUnresolvedLinks() { }
    public void SaveSettings(ClashOpeningSettings settings) => Saved.Add(settings);
    public void Post(Action action) => action();
}

public sealed class ClashReviewViewModelTests
{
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
        Assert.True(vm.ShowUnknown);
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

        vm.ApplyUpdate(new ClashPaneUpdate("Готово", null, false));

        Assert.Equal("Готово", vm.StatusText);
    }

    [Fact]
    public void OpenReportWithoutActiveDocumentExplainsAndStops()
    {
        var (vm, host) = Create();
        host.HasActiveDocument = false;

        vm.OpenReportCommand.Execute(null);

        Assert.Equal("Сначала откройте проект Revit, к которому относится отчёт.", vm.StatusText);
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

        await vm.ReadReportAsync(missing);

        Assert.StartsWith("Не удалось загрузить отчёт", vm.StatusText);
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
            await closed.ReadReportAsync(report);

            Assert.Equal(0, closedHost.BindReportCalls);

            var (open, openHost) = Create();
            openHost.IsImportDocumentValid = true;
            await open.ReadReportAsync(report);

            Assert.Equal(1, openHost.BindReportCalls);
        }
        finally
        {
            File.Delete(report);
        }
    }

    [Fact]
    public void ProgressNamesTheQueuedLinkLoad()
    {
        var (vm, host) = Create();
        host.QueuedRequest = new ClashPaneLoadLinks(Array.Empty<ClashElement[]>(), "report.html", "summary");

        vm.UpdateProgress();

        Assert.True(vm.ProgressActive);
        Assert.Equal("Загрузка связей отчёта: 0…", vm.ProgressText);
    }

    [Fact]
    public void ProgressIsIdleWithoutQueuedWork()
    {
        var (vm, _) = Create();

        vm.UpdateProgress();

        Assert.False(vm.ProgressActive);
        Assert.Equal("", vm.ProgressText);
    }
}
