using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using Microsoft.Extensions.Logging.Abstractions;
using TestSupport;
using Xunit;

namespace ClashWorksModule.Tests;

public sealed class ClashAutoFixTests
{
    private static readonly (string ModelName, string ModelPath, string? CentralPath) ProjectKey =
        ("Model", @"C:\Model.rvt", null);

    private static ClashIssue MakeIssue(
        string name,
        long localId,
        long linkId = 100,
        ClashWallGroup wallGroup = ClashWallGroup.Cut,
        ClashStatus status = ClashStatus.New,
        bool isLinkMissing = false,
        int listOrder = 0,
        ClashHostKind? hostKind = null)
    {
        var issue = new ClashIssue(
            name,
            "Group",
            status,
            "",
            new ClashElement(localId, "Model", @"C:\Model.rvt"),
            new ClashElement(linkId, "OV", @"C:\OV.rvt"),
            null)
        {
            HostKind = hostKind ?? (wallGroup == ClashWallGroup.None ? ClashHostKind.None : ClashHostKind.Wall),
            WallGroup = wallGroup,
            IsLinkMissing = isLinkMissing,
            ListOrder = listOrder,
        };
        return issue;
    }

    private static string WriteReport(string directory, string fileName, params (string Name, ClashStatus Status, long LocalId, long LinkId)[] rows)
    {
        string path = Path.Combine(directory, fileName);
        static string StatusText(ClashStatus status) => status switch
        {
            ClashStatus.Active => "Активн.",
            ClashStatus.Reviewed => "Проверено",
            ClashStatus.Approved => "Утверждено",
            ClashStatus.Resolved => "Исправлено",
            _ => "Создать",
        };

        string rowHtml = string.Join("\n", rows.Select(row =>
            $"""
            <tr>
              <td>{row.Name}</td>
              <td>{StatusText(row.Status)}</td>
              <td class="item1Content">Идентификатор элемента: {row.LocalId}</td>
              <td class="item1Content">C:\Model.rvt</td>
              <td class="item2Content">Идентификатор элемента: {row.LinkId}</td>
              <td class="item2Content">C:\OV.rvt</td>
            </tr>
            """));

        string html =
            $"""
            <html>
            <body>
              <table class="testSummaryTable"><tr><td class="testName">Test1</td></tr></table>
              <table class="mainTable">
                <tr class="headerRow">
                  <td>Имя конфликта</td>
                  <td>Статус</td>
                  <td class="item1Header">ID объекта</td>
                  <td class="item1Header">Путь</td>
                  <td class="item2Header">ID объекта</td>
                  <td class="item2Header">Путь</td>
                </tr>
                {rowHtml}
              </table>
            </body>
            </html>
            """;
        File.WriteAllText(path, html);
        return path;
    }

    private static async Task<(ClashReviewViewModel Vm, FakeHost Host)> CreateLoadedVmAsync(
        string reportPath,
        ClashOpeningSettings? settings = null,
        ClashWallGroupSettings? wallGroupSettings = null,
        IReadOnlyDictionary<long, ClashWallGroup>? wallGroupsByLocalId = null)
    {
        var host = new FakeHost
        {
            HasActiveDocument = true,
            IsImportDocumentValid = true,
            IsReportDocumentActive = true,
            IsReportDocumentValid = true,
            IsReportDocumentEditable = true,
        };
        var vm = new ClashReviewViewModel(
            host,
            settings ?? new ClashOpeningSettings(),
            NullLogger.Instance,
            wallGroupSettings ?? new ClashWallGroupSettings());
        await vm.ReadReportsAsync([reportPath]);
        host.RaiseListPlacementCompleted(Assert.Single(host.GroupedTests));
        Assert.True(vm.HasListPlacement);
        if (wallGroupsByLocalId is not null)
        {
            foreach (ClashIssue issue in vm.ProjectIssues)
            {
                if (issue.FirstElement is { } first && wallGroupsByLocalId.TryGetValue(first.Id, out ClashWallGroup group))
                {
                    issue.WallGroup = group;
                }
            }
        }
        return (vm, host);
    }

    [Fact]
    public void BuildPlanFiltersStrictlyToCutWallsAndOrdersByLocalElementId()
    {
        ClashIssue wall200Order1 = MakeIssue("C1", localId: 200, wallGroup: ClashWallGroup.Cut, listOrder: 1);
        ClashIssue wall100Order5 = MakeIssue("C2", localId: 100, wallGroup: ClashWallGroup.Cut, listOrder: 5);
        ClashIssue wall100Order2 = MakeIssue("C3", localId: 100, wallGroup: ClashWallGroup.Cut, listOrder: 2);
        ClashIssue skipWall = MakeIssue("Skip", localId: 10, wallGroup: ClashWallGroup.Skip);
        ClashIssue manualWall = MakeIssue("Manual", localId: 11, wallGroup: ClashWallGroup.Manual);
        ClashIssue nonWall = MakeIssue("Floor", localId: 12, wallGroup: ClashWallGroup.None);
        ClashIssue active = MakeIssue("Active", localId: 13, wallGroup: ClashWallGroup.Cut, status: ClashStatus.Active);
        ClashIssue reviewed = MakeIssue("Reviewed", localId: 14, wallGroup: ClashWallGroup.Cut, status: ClashStatus.Reviewed);
        ClashIssue approved = MakeIssue("Approved", localId: 15, wallGroup: ClashWallGroup.Cut, status: ClashStatus.Approved);
        ClashIssue resolved = MakeIssue("Resolved", localId: 16, wallGroup: ClashWallGroup.Cut, status: ClashStatus.Resolved);
        ClashIssue missingLink = MakeIssue("NoLink", localId: 17, wallGroup: ClashWallGroup.Cut, isLinkMissing: true);
        var incomplete = new ClashIssue("Incomplete", "Group", ClashStatus.New, "", new ClashElement(18, "Model", @"C:\Model.rvt"), null, null)
        {
            WallGroup = ClashWallGroup.Cut,
        };
        ClashIssue inner = MakeIssue("Inner", localId: 100, linkId: 101, wallGroup: ClashWallGroup.Cut);
        ClashIssue outer = MakeIssue("Outer", localId: 100, linkId: 100, wallGroup: ClashWallGroup.Cut, listOrder: 9);
        ClashIssue.MergeLayers([outer, inner], item => item.Id == 101 ? (100, ClashLayer.Body) : item.Id == 100 ? (100, ClashLayer.Insulation) : null);

        Assert.True(inner.IsInner);

        ClashAutoFixPlan plan = ClashAutoFix.BuildPlan(
            [wall200Order1, wall100Order5, wall100Order2, skipWall, manualWall, nonWall, active, reviewed, approved, resolved, missingLink, incomplete, inner, outer],
            ProjectKey,
            new ClashOpeningSettings(LocalHostMode: ClashOpeningMode.Opening, AutoFixMarkResolved: true));

        Assert.Equal(["C3", "C2", "Outer", "C1"], plan.Candidates.Select(item => item.Name).ToArray());
        Assert.Equal(1, plan.SkippedWallSkipCount);
        Assert.Equal(1, plan.SkippedWallManualCount);
        Assert.Equal(1, plan.SkippedNonWallCount);
        Assert.Equal(3, plan.SkippedBlockedStatusCount);
        Assert.Equal(1, plan.SkippedResolvedCount);
        Assert.Equal(1, plan.SkippedMissingLinkCount);
        Assert.Equal(1, plan.SkippedIncompleteCount);

        string message = plan.FormatConfirmationMessage();
        Assert.Contains("Вырезание отверстий", message);
        Assert.Contains("Будет обработано коллизий (стены «Вырезать»): 4", message);
        Assert.Contains("Конструкции «Пропустить»: 1", message);
        Assert.Contains("Конструкции «Вручную»: 1", message);
        Assert.Contains("«Исправлено»", message);
    }

    [Fact]
    public void BuildPlanIncludesCutFloorsOrdersWallsThenFloorsAndFormatsConfirmation()
    {
        ClashIssue floorCut2 = MakeIssue("F2", localId: 300, wallGroup: ClashWallGroup.Cut, hostKind: ClashHostKind.Floor);
        ClashIssue floorCut1 = MakeIssue("F1", localId: 150, wallGroup: ClashWallGroup.Cut, hostKind: ClashHostKind.Floor);
        ClashIssue floorSkip = MakeIssue("FSkip", localId: 160, wallGroup: ClashWallGroup.Skip, hostKind: ClashHostKind.Floor);
        ClashIssue floorManual = MakeIssue("FManual", localId: 170, wallGroup: ClashWallGroup.Manual, hostKind: ClashHostKind.Floor);
        ClashIssue wallCut = MakeIssue("W1", localId: 500, wallGroup: ClashWallGroup.Cut, hostKind: ClashHostKind.Wall);

        ClashAutoFixPlan mixed = ClashAutoFix.BuildPlan(
            [floorCut2, floorCut1, floorSkip, floorManual, wallCut],
            ProjectKey,
            new ClashOpeningSettings(LocalHostMode: ClashOpeningMode.Opening, AutoFixMarkResolved: true));

        Assert.Equal(["W1", "F1", "F2"], mixed.Candidates.Select(item => item.Name).ToArray());
        Assert.Equal(1, mixed.WallCandidateCount);
        Assert.Equal(2, mixed.FloorCandidateCount);
        Assert.Equal(1, mixed.SkippedWallSkipCount);
        Assert.Equal(1, mixed.SkippedWallManualCount);
        Assert.Contains("Будет обработано коллизий («Вырезать»): 3 (стен: 1, перекрытий: 2)", mixed.FormatConfirmationMessage());

        ClashAutoFixPlan floorsOnly = ClashAutoFix.BuildPlan(
            [floorCut2, floorCut1],
            ProjectKey,
            new ClashOpeningSettings(LocalHostMode: ClashOpeningMode.Opening, AutoFixMarkResolved: true));
        Assert.Contains("Будет обработано коллизий (перекрытия «Вырезать»): 2", floorsOnly.FormatConfirmationMessage());
    }

    [Fact]
    public async Task AutoFixRunsOnCutFloorsAndBatchSavesResolvedStatus()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "floors.html", ("F1", ClashStatus.New, 20, 201));
        var (vm, host) = await CreateLoadedVmAsync(path, new ClashOpeningSettings(AutoFixMarkResolved: true));
        ClashIssue f1 = vm.ProjectIssues.Single();
        f1.HostKind = ClashHostKind.Floor;
        f1.WallGroup = ClashWallGroup.Cut;

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        Assert.True(vm.IsAutoFixRunning);
        var step = Assert.IsType<ClashPaneAutoFixStep>(Assert.Single(host.RaisedRequests).Request);
        Assert.Equal("F1", step.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step.Issue, ClashAutoFixOutcome.Created, "ok", ReadyToResolve: true, ElementId: 2001),
        });
        await vm.PendingResolution;

        Assert.False(vm.IsAutoFixRunning);
        Assert.True(f1.MarkedResolved);
        Assert.Equal(ClashStatus.Resolved, ClashReportReader.Read(path)[0].Issues.Single().ReportStatus);
    }

    [Fact]
    public async Task StartAutoFixShowsWarningAndSkipsConfirmationWhenNoCutCandidates()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 100));
        var (vm, host) = await CreateLoadedVmAsync(path, wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Manual });
        host.RaisedRequests.Clear();

        vm.AutoFixCommand.Execute(null);

        Assert.Null(host.LastConfirmedAutoFixPlan);
        Assert.Empty(host.RaisedRequests);
        Assert.False(vm.IsAutoFixRunning);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
    }

    [Fact]
    public async Task DeclinedConfirmationRaisesNoRequests()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 100));
        var (vm, host) = await CreateLoadedVmAsync(path, wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });
        host.RaisedRequests.Clear();
        host.ConfirmAutoFixResult = false;

        vm.AutoFixCommand.Execute(null);

        Assert.NotNull(host.LastConfirmedAutoFixPlan);
        Assert.Single(host.LastConfirmedAutoFixPlan!.Candidates);
        Assert.Empty(host.RaisedRequests);
        Assert.False(vm.IsAutoFixRunning);
    }

    [Fact]
    public async Task MultiStepRunProcessesSequentiallyRefreshesOnceAndBatchSavesResolvedStatuses()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(
            temp.Create(),
            "report.html",
            ("C1", ClashStatus.New, 10, 101),
            ("C1_Inner", ClashStatus.New, 10, 102),
            ("C2", ClashStatus.New, 10, 201),
            ("C3", ClashStatus.New, 20, 301),
            ("C4", ClashStatus.New, 30, 401),
            ("C5", ClashStatus.New, 40, 501));

        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: true),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup>
            {
                [10] = ClashWallGroup.Cut,
                [20] = ClashWallGroup.Cut,
                [30] = ClashWallGroup.Cut,
                [40] = ClashWallGroup.Cut,
            });

        // Merge C1_Inner under C1 so both rows must be written when C1 resolves.
        ClashIssue c1 = vm.ProjectIssues.Single(i => i.Name == "C1");
        ClashIssue c1Inner = vm.ProjectIssues.Single(i => i.Name == "C1_Inner");
        ClashIssue.MergeLayers([c1, c1Inner], item => item.Id == 102 ? (101, ClashLayer.Body) : item.Id == 101 ? (101, ClashLayer.Insulation) : null);
        Assert.True(c1Inner.IsInner);

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        Assert.True(vm.IsAutoFixRunning);
        Assert.False(vm.IsProgressIndeterminate);
        Assert.Equal(5, vm.ProgressMaximum);
        Assert.Equal(0, vm.ProgressValue);

        // Step 0: Created (ReadyToResolve)
        var step0 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.True(step0.IsFirstStep);
        Assert.Equal("C1", step0.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashAutoFixOutcome.Created, "ok", ReadyToResolve: true, ElementId: 1001),
        });

        // Step 1: Merged (ReadyToResolve)
        var step1 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.False(step1.IsFirstStep);
        Assert.Equal("C2", step1.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step1.Issue, ClashAutoFixOutcome.Merged, "ok", ReadyToResolve: true, ElementId: 1002),
        });

        // Step 2: AlreadyCurrent (ReadyToResolve)
        var step2 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C3", step2.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step2.Issue, ClashAutoFixOutcome.AlreadyCurrent, "ok", ReadyToResolve: true, ElementId: 1003),
        });

        // Step 3: Skipped
        var step3 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C4", step3.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step3.Issue, ClashAutoFixOutcome.Skipped, "too thin"),
        });

        // Step 4: Failed
        var step4 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C5", step4.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step4.Issue, ClashAutoFixOutcome.Failed, "error"),
        });

        await vm.PendingResolution;

        Assert.False(vm.IsAutoFixRunning);
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneRefreshView);
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        Assert.Contains("создано: 1", vm.StatusText);
        Assert.Contains("объединено: 1", vm.StatusText);
        Assert.Contains("уже актуально: 1", vm.StatusText);
        Assert.Contains("помечено решёнными: 3", vm.StatusText);
        Assert.Contains("пропущено: 1", vm.StatusText);
        Assert.Contains("ошибок: 1", vm.StatusText);

        Assert.True(c1.MarkedResolved);
        Assert.True(c1Inner.MarkedResolved);
        Assert.True(vm.ProjectIssues.Single(i => i.Name == "C2").MarkedResolved);
        Assert.True(vm.ProjectIssues.Single(i => i.Name == "C3").MarkedResolved);
        Assert.False(vm.ProjectIssues.Single(i => i.Name == "C4").MarkedResolved);
        Assert.False(vm.ProjectIssues.Single(i => i.Name == "C5").MarkedResolved);

        IReadOnlyList<ClashTest> reread = ClashReportReader.Read(path);
        IReadOnlyList<ClashIssue> rereadIssues = reread[0].Issues;
        Assert.Equal(ClashStatus.Resolved, rereadIssues.Single(i => i.Name == "C1").ReportStatus);
        Assert.Equal(ClashStatus.Resolved, rereadIssues.Single(i => i.Name == "C1_Inner").ReportStatus);
        Assert.Equal(ClashStatus.Resolved, rereadIssues.Single(i => i.Name == "C2").ReportStatus);
        Assert.Equal(ClashStatus.Resolved, rereadIssues.Single(i => i.Name == "C3").ReportStatus);
        Assert.Equal(ClashStatus.New, rereadIssues.Single(i => i.Name == "C4").ReportStatus);
        Assert.Equal(ClashStatus.New, rereadIssues.Single(i => i.Name == "C5").ReportStatus);
    }

    [Fact]
    public async Task CancelAutoFixStopsAfterCurrentStepAndFlushesResolvedRows()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(
            temp.Create(),
            "report.html",
            ("C1", ClashStatus.New, 10, 101),
            ("C2", ClashStatus.New, 20, 201));

        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: true),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut, [20] = ClashWallGroup.Cut });

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        var step0 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.True(vm.CancelAutoFixCommand.CanExecute(null));
        vm.CancelAutoFixCommand.Execute(null);
        Assert.True(vm.IsAutoFixCancelling);
        Assert.False(vm.CancelAutoFixCommand.CanExecute(null));

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashAutoFixOutcome.Created, "ok", ReadyToResolve: true, ElementId: 1001),
        });
        await vm.PendingResolution;

        Assert.False(vm.IsAutoFixRunning);
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneAutoFixStep);
        Assert.Contains("Автоисправление остановлено", vm.StatusText);
        Assert.Contains("обработано 1 из 2", vm.StatusText);
        Assert.Contains("помечено решёнными: 1", vm.StatusText);
        Assert.Equal(ClashStatus.Resolved, ClashReportReader.Read(path)[0].Issues.Single(i => i.Name == "C1").ReportStatus);
        Assert.Equal(ClashStatus.New, ClashReportReader.Read(path)[0].Issues.Single(i => i.Name == "C2").ReportStatus);
    }

    [Fact]
    public async Task AutoFixWithMarkResolvedDisabledLeavesHtmlUntouched()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        string originalHtml = File.ReadAllText(path);

        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: false),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });

        Assert.False(vm.AutoFixMarkResolved);
        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        Assert.False(host.LastConfirmedAutoFixPlan!.MarkResolved);
        var step0 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashAutoFixOutcome.Created, "ok", ReadyToResolve: false, ElementId: 1001),
        });
        await vm.PendingResolution;

        Assert.Equal(originalHtml, File.ReadAllText(path));
        Assert.Equal(ClashMessageSeverity.Info, vm.StatusSeverity);
    }

    [Fact]
    public async Task ExternalHtmlChangeDuringBatchSaveReportsErrorWithoutMarkingInMemory()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));

        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: true),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        // Simulate external modification that changes the clash row so WriteStatus throws InvalidDataException.
        File.WriteAllText(path, File.ReadAllText(path).Replace("<td>C1</td>", "<td>C1_CHANGED</td>"));

        var step0 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashAutoFixOutcome.Created, "ok", ReadyToResolve: true, ElementId: 1001),
        });
        await vm.PendingResolution;

        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        Assert.Contains("Не удалось сохранить статусы в HTML-отчёт", vm.StatusText);
        Assert.False(vm.ProjectIssues.Single(i => i.Name == "C1").MarkedResolved);
    }

    [Fact]
    public async Task StartAutoFixWithSelectedRowDoesNotQueuePreviewsOrPendingLinks()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: false),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });

        ClashIssue c1 = vm.ProjectIssues.Single(i => i.Name == "C1");
        host.IsRequestQueued = true;
        vm.SetSelection([c1], c1);
        Assert.True(vm.NeedsPreviewRetry);

        host.IsRequestQueued = false;
        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        Assert.True(vm.IsAutoFixRunning);
        Assert.False(vm.NeedsPreviewRetry);
        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPanePreview);
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneAutoFixStep);

        // Even while Revit reports idle between steps, UpdateProgress must not fire preview/link retries.
        vm.UpdateProgress();
        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPanePreview or ClashPaneLoadLinks);
    }

    [Fact]
    public async Task RunningBatchCannotChangeRulesOrRescanFromOpenGroupsWindow()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var (vm, host) = await CreateLoadedVmAsync(path,
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });
        vm.AutoFixCommand.Execute(null);
        Assert.True(vm.IsAutoFixRunning);
        vm.ApplyWallGroupSettings(new ClashWallGroupSettings(skipPrefixes: ["ПМ"]));
        vm.RequestWallScan();
        Assert.Empty(host.SavedWallGroups);
        Assert.Equal(0, host.WallScanRequests);
        Assert.Equal(ClashWallGroup.Cut, vm.ProjectIssues[0].WallGroup);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AutoFixWaitsForCurrentHostClassification(bool grouping)
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var (vm, host) = await CreateLoadedVmAsync(path,
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });
        host.IsGroupingPending = grouping;
        host.IsWallScanPending = !grouping;
        vm.AutoFixCommand.Execute(null);
        Assert.Null(host.LastConfirmedAutoFixPlan);
        Assert.False(vm.IsAutoFixRunning);
    }

    [Fact]
    public async Task ChangedMarkDuringConfirmationInvalidatesAutoFixPlan()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var host = new FakeHost
        {
            HasActiveDocument = true,
            IsImportDocumentValid = true,
            IsReportDocumentActive = true,
            IsReportDocumentValid = true,
            IsReportDocumentEditable = true,
        };
        void Scan(string mark) => host.RaiseWallScanCompleted(
            ClashWallScanSnapshot.Build("Model", [(10, mark)]) with { SourceTests = Assert.Single(host.GroupedTests) });

        var confirmingHost = new CallbackConfirmHost(host, () => Scan("Б-1"));
        var vm = new ClashReviewViewModel(confirmingHost, new ClashOpeningSettings(), NullLogger.Instance,
            new ClashWallGroupSettings(["А"], ["Б"]));
        await vm.ReadReportsAsync([path]);
        Scan("А-1");
        Assert.Equal(ClashWallGroup.Cut, Assert.Single(vm.ProjectIssues).WallGroup);
        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);
        Assert.Equal(ClashWallGroup.Skip, vm.ProjectIssues[0].WallGroup);
        Assert.False(vm.IsAutoFixRunning);
        Assert.DoesNotContain(host.RaisedRequests, request => request.Request is ClashPaneAutoFixStep);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
    }

    [Fact]
    public async Task ConfirmationModalInvalidatingStateAbortsStart()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var (vm, host) = await CreateLoadedVmAsync(
            path,
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });

        var confirmingHost = new CallbackConfirmHost(host, () => host.IsReportDocumentEditable = false);
        var vm2 = new ClashReviewViewModel(confirmingHost, new ClashOpeningSettings(), NullLogger.Instance);
        host.IsReportDocumentEditable = true;
        await vm2.ReadReportsAsync([path]);
        vm2.ProjectIssues.Single(i => i.Name == "C1").WallGroup = ClashWallGroup.Cut;
        host.RaisedRequests.Clear();

        vm2.AutoFixCommand.Execute(null);

        Assert.False(vm2.IsAutoFixRunning);
        Assert.Empty(host.RaisedRequests);
        Assert.Equal(ClashMessageSeverity.Warning, vm2.StatusSeverity);
    }

    [Fact]
    public async Task OrphanedAutoFixStepAfterCloseIsIgnored()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var (vm, host) = await CreateLoadedVmAsync(
            path,
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });

        vm.AutoFixCommand.Execute(null);
        ClashIssue c1 = vm.ProjectIssues.Single(i => i.Name == "C1");
        vm.Close();
        string statusBefore = vm.StatusText;

        vm.ApplyUpdate(new ClashPaneUpdate("stale message", null, false)
        {
            Severity = ClashMessageSeverity.Error,
            AutoFixStep = new ClashAutoFixStepResult(c1, ClashAutoFixOutcome.Failed, "stale"),
        });

        Assert.Equal(statusBefore, vm.StatusText);
        Assert.False(vm.IsAutoFixRunning);
    }

    [Fact]
    public async Task FinalRefreshViewIsPostedAfterExternalEventReturns()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: false),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut });

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);
        var step0 = Assert.IsType<ClashPaneAutoFixStep>(Assert.Single(host.RaisedRequests).Request);

        var posted = new List<Action>();
        host.Dispatch = action => posted.Add(action);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashAutoFixOutcome.Created, "ok", ElementId: 1001),
        });

        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPaneRefreshView);
        Assert.Single(posted);
        posted[0]();
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneRefreshView);
    }

    private sealed class CallbackConfirmHost(FakeHost inner, Action onConfirm) : IClashReviewHost
    {
        public event Action<ClashPaneUpdate>? FocusUpdated { add => inner.FocusUpdated += value; remove => inner.FocusUpdated -= value; }
        public event Action<ClashWallScanSnapshot?>? WallScanCompleted { add => inner.WallScanCompleted += value; remove => inner.WallScanCompleted -= value; }
        public event Action<ClashPaneRequest, ClashElement[], string?[]>? LinkSearchRequested { add => inner.LinkSearchRequested += value; remove => inner.LinkSearchRequested -= value; }
        public event Action? ActiveDocumentChanged { add => inner.ActiveDocumentChanged += value; remove => inner.ActiveDocumentChanged -= value; }

        public bool HasActiveDocument => inner.HasActiveDocument;
        public bool IsReportDocumentActive => inner.IsReportDocumentActive;
        public bool IsReportDocumentValid => inner.IsReportDocumentValid;
        public bool IsReportDocumentEditable => inner.IsReportDocumentEditable;
        public bool IsImportDocumentValid => inner.IsImportDocumentValid;
        public bool IsRequestQueued => inner.IsRequestQueued;
        public bool CanSupersedePending => inner.CanSupersedePending;
        public bool IsGroupingPending => inner.IsGroupingPending;
        public bool IsWallScanPending => inner.IsWallScanPending;
        public bool HasPendingClear => inner.HasPendingClear;
        public ClashPaneRequest? QueuedRequest => inner.QueuedRequest;
        public bool CanResolve(ClashIssue issue) => inner.CanResolve(issue);
        public bool WasZoneZoomed(ClashIssue issue) => inner.WasZoneZoomed(issue);
        public IReadOnlyList<string>? PickReportFiles() => inner.PickReportFiles();
        public void BeginImport() => inner.BeginImport();
        public void BindReport() => inner.BindReport();
        public (string ModelName, string ModelPath, string? CentralPath) ImportProjectKey() => inner.ImportProjectKey();
        public void OpenLog(ClashDocumentRole role) => inner.OpenLog(role);
        public bool TryRaise(ClashPaneRequest request, bool allowSupersedePreview) => inner.TryRaise(request, allowSupersedePreview);
        public bool TryRaiseGrouping(IReadOnlyList<ClashTest> tests, (string ModelName, string ModelPath, string? CentralPath) projectKey) => inner.TryRaiseGrouping(tests, projectKey);
        public bool TryRaiseWallScan(ClashWallScanScope scope) => inner.TryRaiseWallScan(scope);
        public bool TryResolve(ClashIssue issue, Func<bool> save) => inner.TryResolve(issue, save);
        public void ForgetUnresolvedLinks() => inner.ForgetUnresolvedLinks();
        public bool ConfirmAutoFix(ClashAutoFixPlan plan) { onConfirm(); return true; }
        public void SaveSettings(ClashOpeningSettings settings) => inner.SaveSettings(settings);
        public void SaveWallGroupSettings(ClashWallGroupSettings settings) => inner.SaveWallGroupSettings(settings);
        public void Post(Action action) => inner.Post(action);
    }
}
