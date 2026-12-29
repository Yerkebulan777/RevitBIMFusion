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
        ClashHostKind? hostKind = null,
        ClashWallGroup? second = null)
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
        if (second is { } secondGroup)
        {
            issue.SecondHostKind = ClashHostKind.Wall;
            issue.SecondHostPrefix = "X";
            issue.SecondHostGroup = secondGroup;
        }
        return issue;
    }

    [Theory]
    [InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual, 1, 0, 0)]
    [InlineData((int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut, 1, 0, 0)]
    [InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip, 0, 1, 0)]
    [InlineData((int)ClashWallGroup.Skip, (int)ClashWallGroup.Cut, 0, 1, 0)]
    [InlineData((int)ClashWallGroup.Manual, (int)ClashWallGroup.Manual, 0, 0, 1)]
    public void BuildPlanSelectsWallPairsByBothGroups(int first, int second, int candidates, int skip, int manual)
    {
        ClashIssue issue = MakeIssue("A", 1, wallGroup: (ClashWallGroup)first, second: (ClashWallGroup)second);

        ClashAutoFixPlan plan = ClashAutoFix.BuildPlan([issue], ProjectKey, new ClashOpeningSettings());

        Assert.Equal((candidates, candidates, skip, manual),
            (plan.Candidates.Count, plan.HostPairCount, plan.SkippedWallSkipCount, plan.SkippedWallManualCount));
        Assert.Equal(candidates > 0, plan.FormatConfirmationMessage().Contains("Пар конструкций: 1"));
    }

    [Theory]
    [InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Cut, true)]
    [InlineData((int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut, true)]
    [InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual, false)]
    [InlineData((int)ClashWallGroup.Skip, (int)ClashWallGroup.Cut, false)]
    public void OnlyCutGroupWallLosesVolume(int cutting, int cut, bool expected) =>
        Assert.Equal(expected, ClashWallJoinRules.CanJoin((ClashWallGroup)cutting, (ClashWallGroup)cut));

    [Theory]
    [InlineData(95, 100, 500, true)]
    [InlineData(94, 100, 500, false)]
    [InlineData(95, 500, 100, true)]
    public void WallDuplicateIsMeasuredAgainstSmallerWall(double common, double first, double second, bool expected) =>
        Assert.Equal(expected, ClashWallJoinRules.IsDuplicate(common, first, second, 95));

    [Theory]
    [InlineData(0.4, 0.2, false, 2, 1, true)]   // thicker wins over the current order
    [InlineData(0.2, 0.4, true, 1, 2, false)]
    [InlineData(0.2, 0.2, true, 2, 1, true)]    // equal: keep the current order
    [InlineData(0.2, 0.2, false, 1, 2, false)]
    [InlineData(0.2, 0.2, null, 1, 2, true)]    // equal, not joined: lower ID
    [InlineData(0.2, 0.2, null, 2, 1, false)]
    public void ThickerWallCuts(double first, double second, bool? already, long firstId, long secondId, bool expected) =>
        Assert.Equal(expected, ClashWallJoinRules.FirstCuts(first, second, already, firstId, secondId));

    [Fact]
    public void LimitsSurviveSaveAndLoad()
    {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.xml");
        try
        {
            var defaults = ClashOpeningSettings.Load(path);
            Assert.Equal(1500, defaults.MaxTrimMm);
            Assert.Equal((150d, 1500d), (defaults.MinOpeningDiagonalMm, defaults.MaxOpeningDiagonalMm));
            Assert.Equal((1000d, 0d), (defaults.WallEdgeMarginMm, defaults.FloorEdgeMarginMm));
            new ClashOpeningSettings(MaxTrimMm: 700, DuplicatePercent: 10, MaxOpeningDiagonalMm: 3000, MinOpeningDiagonalMm: 80, WallEdgeMarginMm: 90, FloorEdgeMarginMm: 120).Save(path);

            ClashOpeningSettings loaded = ClashOpeningSettings.Load(path);

            Assert.Equal((700d, 50d, 3000d), (loaded.MaxTrimMm, loaded.DuplicatePercent, loaded.MaxOpeningDiagonalMm));
            Assert.Equal((80d, 90d, 120d), (loaded.MinOpeningDiagonalMm, loaded.WallEdgeMarginMm, loaded.FloorEdgeMarginMm));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("MaxOpeningDiagonalMm", 100, 0, 100)]
    [InlineData("MaxOpeningDiagonalMm", 3000, 150, 3000)]
    [InlineData("MinOpeningDiagonalMm", 2000, 2000, 2000)]
    public void OldSettingsWithOneDiagonalKeepAValidRange(string name, int value, double minimum, double maximum)
    {
        using var temp = new TempDirectory();
        string path = Path.Combine(temp.Create(), "ClashOpening.xml");
        File.WriteAllText(path, $"<ClashOpeningSettings><{name}>{value}</{name}></ClashOpeningSettings>");

        var settings = ClashOpeningSettings.Load(path);

        Assert.Equal((minimum, maximum), (settings.MinOpeningDiagonalMm, settings.MaxOpeningDiagonalMm));
    }

    [Theory]
    [InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut)]
    [InlineData((int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip, (int)ClashWallGroup.Skip)]
    [InlineData((int)ClashWallGroup.Manual, (int)ClashWallGroup.Cut, (int)ClashWallGroup.Manual)]
    [InlineData((int)ClashWallGroup.Skip, (int)ClashWallGroup.Cut, (int)ClashWallGroup.Skip)]
    public void FloorPairFollowsWallGroup(int wall, int floor, int expected) =>
        Assert.Equal((ClashWallGroup)expected,
            ClashWallJoinRules.PairGroup((ClashWallGroup)wall, (ClashWallGroup)floor, ClashHostKind.Floor));

    [Fact]
    public void SummaryNamesOnlyFixedClashesThatTookASubstitute()
    {
        var summary = new ClashAutoFixSummary(3);
        summary.Record(new ClashAutoFixStepResult(MakeIssue("Fixed", 1), ClashFixOutcome.Created, "", Substituted: true));
        summary.Record(new ClashAutoFixStepResult(MakeIssue("Untouched", 2), ClashFixOutcome.Failed, "", Substituted: true));
        summary.Record(new ClashAutoFixStepResult(MakeIssue("Left", 3), ClashFixOutcome.Skipped, "", Substituted: true));

        Assert.Equal(["Fixed"], summary.SubstitutedClashes);
        Assert.Contains("Проверьте замену элементов: Fixed.", summary.FormatSummary());

        var onlySubstitute = new ClashAutoFixSummary(1);
        onlySubstitute.Record(new ClashAutoFixStepResult(MakeIssue("Fixed", 1), ClashFixOutcome.Created, "", Substituted: true));
        Assert.Equal(ClashMessageSeverity.Warning, onlySubstitute.Severity);
    }

    [Fact]
    public void SummaryCountsTrimmedWalls()
    {
        var summary = new ClashAutoFixSummary(1);
        summary.Record(new ClashAutoFixStepResult(MakeIssue("A", 1), ClashFixOutcome.Trimmed, ""));

        Assert.True(summary.HasModelChanges);
        Assert.Contains("стена подрезана: 1", summary.FormatSummary());
    }

    [Theory]
    [InlineData(2.0, 4.0, 4.0, 0.0, true)]   // prism through the whole wall
    [InlineData(2.04, 4.0, 4.16, 0.0, true)] // faces within 5 %
    [InlineData(2.1, 4.0, 4.4, 0.0, false)]  // faces 10 % apart
    [InlineData(1.2, 4.0, 4.0, 0.0, false)]  // part of the thickness
    [InlineData(2.0, 4.0, 0.0, 0.0, false)]  // does not reach the far face
    [InlineData(2.0, 4.0, 4.0, 0.2, true)]   // mitred end, shift within half the width
    [InlineData(2.0, 4.0, 4.0, 0.3, false)]  // crosses at an angle
    [InlineData(0.0, 0.0, 0.0, 0.0, false)]
    public void OverlapMustBeAStraightPrism(double volume, double front, double back, double shift, bool expected) =>
        Assert.Equal(expected, ClashWallJoinRules.IsPrism(volume, front, back, shift, 0.5));

    [Theory] // wall is 10 long, 3 high
    [InlineData(0, 10, 2.8, 3, 2.0, (int)ClashWallFit.Top)]
    [InlineData(0, 10, 0, 0.2, 2.0, (int)ClashWallFit.Bottom)]
    [InlineData(0, 0.3, 0, 3, 0.9, (int)ClashWallFit.Start)]
    [InlineData(9.7, 10, 0, 3, 0.9, (int)ClashWallFit.End)]
    [InlineData(0, 4, 2.8, 3, 0.8, (int)ClashWallFit.None)]   // part of the length
    [InlineData(4, 4.3, 0, 3, 0.9, (int)ClashWallFit.None)]   // splits the wall
    [InlineData(0, 10, 0, 3, 30.0, (int)ClashWallFit.None)]   // whole wall
    [InlineData(0, 10, 2.8, 3, 1.0, (int)ClashWallFit.None)]  // slanted, not a rectangle
    public void OnlyAFullStripOnOneSideFitsParameters(
        double minU, double maxU, double minZ, double maxZ, double area, int expected) =>
        Assert.Equal((ClashWallFit)expected,
            ClashWallJoinRules.Fit((0, 10, 0, 3), (minU, maxU, minZ, maxZ), area, 0.001));

    [Theory]
    [InlineData(10.0, 3.0, 3.0, false)]
    [InlineData(10.0, 3.5, 3.0, true)]
    [InlineData(3.5, 3.5, 3.0, true)]
    public void TrimDepthIsTheSmallerSide(double du, double dz, double max, bool expected) =>
        Assert.Equal(expected, ClashWallJoinRules.ExceedsTrim(du, dz, max));

    [Theory]
    [InlineData(1, 1, 1, true)]
    [InlineData(1, 2, 2, true)]
    [InlineData(1, 1, 2, false)]  // would make a hole
    [InlineData(1, 2, 1, false)]  // would open an existing hole
    [InlineData(2, 1, 2, false)]  // splits the wall
    [InlineData(0, 1, 0, false)]  // removes the wall
    public void OnlyTheOuterContourMayChange(int solids, int before, int after, bool expected) =>
        Assert.Equal(expected, ClashWallJoinRules.IsEdgeTrim(solids, before, after));

    [Fact]
    public void SummaryCountsJoinedWalls()
    {
        var summary = new ClashAutoFixSummary(1);
        summary.Record(new ClashAutoFixStepResult(MakeIssue("A", 1), ClashFixOutcome.Joined, ""));

        Assert.True(summary.HasModelChanges);
        Assert.Contains("геометрия объединена: 1", summary.FormatSummary());
    }

    private static string WriteReport(string directory, string fileName, params (string Name, ClashStatus Status, long LocalId, long LinkId)[] rows) =>
        WriteReport(directory, fileName, rows.Select(r => (r.Name, r.Status, r.LocalId, r.LinkId, @"C:\OV.rvt")).ToArray());

    private static string WriteReport(string directory, string fileName, params (string Name, ClashStatus Status, long LocalId, long LinkId, string LinkPath)[] rows)
    {
        string path = Path.Combine(directory, fileName);
        static string StatusText(ClashStatus status) => status switch
        {
            ClashStatus.Active => "Активн.",
            ClashStatus.Reviewed => "Проанализировано",
            ClashStatus.Approved => "Подтверждено",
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
              <td class="item2Content">{row.LinkPath}</td>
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

    private static FakeHost EditableHost() => new()
    {
        HasActiveDocument = true,
        IsImportDocumentValid = true,
        IsReportDocumentActive = true,
        IsReportDocumentValid = true,
        IsReportDocumentEditable = true,
    };

    private static async Task<(ClashReviewViewModel Vm, FakeHost Host)> CreateLoadedVmAsync(
        string reportPath,
        ClashOpeningSettings? settings = null,
        ClashWallGroupSettings? wallGroupSettings = null,
        IReadOnlyDictionary<long, ClashWallGroup>? wallGroupsByLocalId = null)
    {
        FakeHost host = EditableHost();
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
        Assert.Contains("Коллизий (стены): 4", message);
        Assert.Contains("Конструкции «Пропустить»: 1", message);
        Assert.Contains("Конструкции «Вручную»: 1", message);
        Assert.Contains("«Исправлено»", message);
    }

    [Fact]
    public void EmptyPlanMessageNamesWhatFilteredEveryClash()
    {
        ClashIssue active = MakeIssue("Active", localId: 1, wallGroup: ClashWallGroup.Cut, status: ClashStatus.Active);

        string message = ClashAutoFix.BuildPlan([active], ProjectKey, new ClashOpeningSettings()).FormatEmptyMessage();

        Assert.Contains("Активн. / Проанализировано / Подтверждено: 1", message);
        Assert.DoesNotContain("Настройте группы", message);
    }

    // "Всё чисто!" and green hang on this: a skip reason left out of the sum would report a live clash as fixed.
    [Fact]
    public void NothingLeftToFixOnlyWhenNoClashWasLeftOut()
    {
        static bool NothingLeft(ClashIssue issue) =>
            ClashAutoFix.BuildPlan([issue], ProjectKey, new ClashOpeningSettings()).NothingLeftToFix;

        Assert.True(NothingLeft(MakeIssue("Resolved", localId: 1, status: ClashStatus.Resolved)));
        Assert.False(NothingLeft(MakeIssue("Blocked", localId: 2, status: ClashStatus.Active)));
        Assert.False(NothingLeft(MakeIssue("NoLink", localId: 3, isLinkMissing: true)));
        Assert.False(NothingLeft(MakeIssue("Skip", localId: 4, wallGroup: ClashWallGroup.Skip)));
        Assert.False(NothingLeft(MakeIssue("Manual", localId: 5, wallGroup: ClashWallGroup.Manual)));
        Assert.False(NothingLeft(MakeIssue("NotAHost", localId: 6, wallGroup: ClashWallGroup.None)));
    }

    // A join moves volume between walls, so an opening checked before it could stop being true.
    [Fact]
    public void BuildPlanJoinsWallPairsBeforeAnyOpening()
    {
        ClashIssue opening = MakeIssue("Opening", localId: 1);
        ClashIssue floor = MakeIssue("Floor", localId: 2, hostKind: ClashHostKind.Floor);
        ClashIssue pair = MakeIssue("Pair", localId: 900, second: ClashWallGroup.Cut);

        ClashAutoFixPlan plan = ClashAutoFix.BuildPlan([opening, floor, pair], ProjectKey, new ClashOpeningSettings());

        Assert.Equal(["Pair", "Opening", "Floor"], plan.Candidates.Select(issue => issue.Name).ToArray());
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
        Assert.Contains("Коллизий: 3 (стен: 1, перекрытий: 2)", mixed.FormatConfirmationMessage());

        ClashAutoFixPlan floorsOnly = ClashAutoFix.BuildPlan(
            [floorCut2, floorCut1],
            ProjectKey,
            new ClashOpeningSettings(LocalHostMode: ClashOpeningMode.Opening, AutoFixMarkResolved: true));
        Assert.Contains("Коллизий (перекрытия): 2", floorsOnly.FormatConfirmationMessage());
    }

    [Fact]
    public async Task AutoFixMarksAForbiddenClashActive()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "floors.html", ("F1", ClashStatus.New, 20, 201));
        var (vm, host) = await CreateLoadedVmAsync(path);
        ClashIssue f1 = vm.ProjectIssues.Single();
        f1.HostKind = ClashHostKind.Floor;
        f1.WallGroup = ClashWallGroup.Cut;
        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        var step = Assert.IsType<ClashPaneAutoFixStep>(Assert.Single(host.RaisedRequests).Request);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step.Issue, ClashFixOutcome.Skipped, "запрещено", Forbidden: true),
        });
        await vm.PendingResolution;

        Assert.Equal(ClashStatus.Active, f1.Status);
        Assert.Equal(ClashStatus.Active, ClashReportReader.Read(path)[0].Issues.Single().ReportStatus);
        Assert.Contains("статус «Активн.»: 1", vm.StatusText);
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
            AutoFixStep = new ClashAutoFixStepResult(step.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: true),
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
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: true),
        });

        // Step 1: Merged (ReadyToResolve)
        var step1 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.False(step1.IsFirstStep);
        Assert.Equal("C2", step1.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step1.Issue, ClashFixOutcome.Merged, "ok", ReadyToResolve: true),
        });

        // Step 2: AlreadyCurrent (ReadyToResolve)
        var step2 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C3", step2.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step2.Issue, ClashFixOutcome.AlreadyCurrent, "ok", ReadyToResolve: true),
        });

        // Step 3: Skipped
        var step3 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C4", step3.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step3.Issue, ClashFixOutcome.Skipped, "too thin"),
        });

        // Step 4: Failed
        var step4 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C5", step4.Issue.Name);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step4.Issue, ClashFixOutcome.Failed, "error"),
        });

        await vm.PendingResolution;

        Assert.False(vm.IsAutoFixRunning);
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneRefreshView);
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        Assert.Contains("создано: 1", vm.StatusText);
        Assert.Contains("объединено: 1", vm.StatusText);
        Assert.Contains("уже актуально: 1", vm.StatusText);
        Assert.Contains("статус «Исправлено»: 3", vm.StatusText);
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
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: true),
        });
        await vm.PendingResolution;

        Assert.False(vm.IsAutoFixRunning);
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneAutoFixStep);
        Assert.Contains("Автоисправление остановлено", vm.StatusText);
        Assert.Contains("обработано 1 из 2", vm.StatusText);
        Assert.Contains("статус «Исправлено»: 1", vm.StatusText);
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
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: false),
        });
        await vm.PendingResolution;

        Assert.Equal(originalHtml, File.ReadAllText(path));
        Assert.Equal(ClashMessageSeverity.Success, vm.StatusSeverity);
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
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: true),
        });
        await vm.PendingResolution;

        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        Assert.Contains("Статусы не сохранены", vm.StatusText);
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
        FakeHost host = EditableHost();
        void Scan(string mark, bool includesListPlacement = false) => host.RaiseWallScanCompleted(
            ClashWallScanSnapshot.Build("Model", [(10, ClashHostKind.Wall, mark)]) with
            {
                SourceTests = Assert.Single(host.GroupedTests),
                IncludesListPlacement = includesListPlacement,
            });

        host.OnConfirmAutoFix = () => Scan("Б-1");
        var vm = new ClashReviewViewModel(host, new ClashOpeningSettings(), NullLogger.Instance,
            new ClashWallGroupSettings(["А"], ["Б"])
                .WithGroup(new(ClashHostKind.Wall, "А", ClashGroupKey.UnreadType), ClashWallGroup.Cut)
                .WithGroup(new(ClashHostKind.Wall, "Б", ClashGroupKey.UnreadType), ClashWallGroup.Skip));
        await vm.ReadReportsAsync([path]);
        Scan("А-1", includesListPlacement: true);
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
        FakeHost host = EditableHost();

        bool confirmCalled = false;
        host.OnConfirmAutoFix = () =>
        {
            confirmCalled = true;
            host.IsReportDocumentEditable = false;
        };
        var vm = new ClashReviewViewModel(host, new ClashOpeningSettings(), NullLogger.Instance);
        await vm.ReadReportsAsync([path]);
        host.RaiseListPlacementCompleted(Assert.Single(host.GroupedTests));
        vm.ProjectIssues.Single(i => i.Name == "C1").WallGroup = ClashWallGroup.Cut;
        host.RaisedRequests.Clear();

        vm.AutoFixCommand.Execute(null);

        Assert.True(confirmCalled);
        Assert.False(vm.IsAutoFixRunning);
        Assert.Empty(host.RaisedRequests);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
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
            AutoFixStep = new ClashAutoFixStepResult(c1, ClashFixOutcome.Failed, "stale"),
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
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok"),
        });

        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPaneRefreshView);
        Assert.Single(posted);
        posted[0]();
        Assert.Single(host.RaisedRequests, r => r.Request is ClashPaneRefreshView);
    }

    [Fact]
    public async Task AbortedStepOnDocumentChangeDoesNotRecordFailureAndStopsCleanly()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));
        FakeHost host = EditableHost();
        var vm = new ClashReviewViewModel(host, new ClashOpeningSettings(AutoFixMarkResolved: false), NullLogger.Instance);
        await vm.ReadReportsAsync([path]);
        host.RaiseListPlacementCompleted(Assert.Single(host.GroupedTests));
        vm.ProjectIssues.Single().WallGroup = ClashWallGroup.Cut;

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);
        var step0 = Assert.IsType<ClashPaneAutoFixStep>(Assert.Single(host.RaisedRequests).Request);

        host.IsReportDocumentEditable = false;
        host.RaiseActiveDocumentChanged();

        Assert.True(vm.IsAutoFixCancelling);
        Assert.Equal("Остановка автоисправления…", vm.ProgressText);
        Assert.True(step0.IsCancelled?.Invoke());

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            Severity = ClashMessageSeverity.Warning,
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Skipped, "Откройте модель отчёта.", Aborted: true),
        });

        Assert.False(vm.IsAutoFixRunning);
        Assert.Equal(ClashMessageSeverity.Warning, vm.StatusSeverity);
        Assert.Contains("Автоисправление остановлено", vm.StatusText);
        Assert.Contains("обработано 0 из 1", vm.StatusText);
        Assert.DoesNotContain("ошибок", vm.StatusText);
        Assert.DoesNotContain("пропущено", vm.StatusText);
    }

    [Fact]
    public async Task CancelBeforePendingStepSignalsCancellationTokenAndAbortedReplyDoesNotCount()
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
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: true),
        });

        var step1 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.False(step1.IsCancelled?.Invoke());
        vm.CancelAutoFixCommand.Execute(null);
        Assert.True(step1.IsCancelled?.Invoke());
        Assert.True(vm.IsAutoFixCancelling);

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            Severity = ClashMessageSeverity.Warning,
            AutoFixStep = new ClashAutoFixStepResult(step1.Issue, ClashFixOutcome.Skipped, "Автоисправление остановлено.", Aborted: true),
        });
        await vm.PendingResolution;

        Assert.False(vm.IsAutoFixRunning);
        Assert.Contains("Автоисправление остановлено", vm.StatusText);
        Assert.Contains("обработано 1 из 2", vm.StatusText);
        Assert.Contains("статус «Исправлено»: 1", vm.StatusText);
        Assert.Equal(ClashStatus.Resolved, ClashReportReader.Read(path)[0].Issues.Single(i => i.Name == "C1").ReportStatus);
        Assert.Equal(ClashStatus.New, ClashReportReader.Read(path)[0].Issues.Single(i => i.Name == "C2").ReportStatus);
    }

    [Fact]
    public async Task MidRunMissingLinkSkipsRemainingIssuesOfThatLinkWithoutRaisingEvents()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(
            temp.Create(),
            "links.html",
            ("C1", ClashStatus.New, 10, 101, @"C:\OV.rvt"),
            ("C2", ClashStatus.New, 20, 102, @"C:\OV.rvt"),
            ("C3", ClashStatus.New, 30, 201, @"C:\VK.rvt"));

        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: false),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup>
            {
                [10] = ClashWallGroup.Cut,
                [20] = ClashWallGroup.Cut,
                [30] = ClashWallGroup.Cut,
            });

        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);

        var step0 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C1", step0.Issue.Name);
        Assert.True(step0.IsFirstStep);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            MissingLinks = [step0.Issue.SecondElement!],
            ReplaceMissingLinks = false,
            Severity = ClashMessageSeverity.Error,
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Failed, "Связь не найдена: OV."),
        });

        var nextStep = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        Assert.Equal("C3", nextStep.Issue.Name);
        Assert.False(nextStep.IsFirstStep);
        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPaneAutoFixStep { Issue.Name: "C2" });

        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(nextStep.Issue, ClashFixOutcome.Created, "ok"),
        });

        Assert.False(vm.IsAutoFixRunning);
        Assert.Contains("обработано 3 из 3", vm.StatusText);
        Assert.Contains("создано: 1", vm.StatusText);
        Assert.Contains("пропущено: 1", vm.StatusText);
        Assert.Contains("ошибок: 1", vm.StatusText);
    }

    [Fact]
    public async Task AutoFixSnapshotsOpeningSettingsAndAbortsIfSettingsChangeDuringConfirmation()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(
            temp.Create(),
            "report.html",
            ("C1", ClashStatus.New, 10, 101),
            ("C2", ClashStatus.New, 20, 201));

        // Part A: settings change during modal confirmation aborts start.
        FakeHost hostA = EditableHost();
        ClashReviewViewModel vmA = null!;
        hostA.OnConfirmAutoFix = () =>
        {
            vmA.PipeClearanceText = "90";
            vmA.CommitSettingsCommand.Execute(null);
        };
        vmA = new ClashReviewViewModel(hostA, new ClashOpeningSettings(PipeClearanceMm: 50, AutoFixMarkResolved: false), NullLogger.Instance);
        await vmA.ReadReportsAsync([path]);
        hostA.RaiseListPlacementCompleted(Assert.Single(hostA.GroupedTests));
        foreach (ClashIssue issue in vmA.ProjectIssues)
        {
            issue.WallGroup = ClashWallGroup.Cut;
        }

        hostA.RaisedRequests.Clear();
        vmA.AutoFixCommand.Execute(null);

        Assert.False(vmA.IsAutoFixRunning);
        Assert.Empty(hostA.RaisedRequests);
        Assert.Equal(ClashMessageSeverity.Warning, vmA.StatusSeverity);
        Assert.Contains("Настройки изменились", vmA.StatusText);

        // Part B: running session keeps the snapshotted settings and wall group rules.
        var initialWallRules = new ClashWallGroupSettings(cutPrefixes: ["А"]);
        var (vmB, hostB) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(PipeClearanceMm: 50, AutoFixMarkResolved: false),
            wallGroupSettings: initialWallRules,
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut, [20] = ClashWallGroup.Cut });

        hostB.RaisedRequests.Clear();
        vmB.AutoFixCommand.Execute(null);
        var step0 = Assert.IsType<ClashPaneAutoFixStep>(hostB.RaisedRequests[^1].Request);
        Assert.Equal(50, step0.Settings.PipeClearanceMm);
        Assert.Same(initialWallRules, step0.WallGroupSettings);

        vmB.PipeClearanceText = "120";
        vmB.CommitSettingsCommand.Execute(null);

        vmB.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok"),
        });

        var step1 = Assert.IsType<ClashPaneAutoFixStep>(hostB.RaisedRequests[^1].Request);
        Assert.Equal(50, step1.Settings.PipeClearanceMm);
        Assert.Same(initialWallRules, step1.WallGroupSettings);
    }

    [Fact]
    public async Task AutoFixRequiresCompletedGroupingAndNoWaitingLinks()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(temp.Create(), "report.html", ("C1", ClashStatus.New, 10, 101));

        // Part A: grouping not completed yet.
        FakeHost hostA = EditableHost();
        var vmA = new ClashReviewViewModel(hostA, new ClashOpeningSettings(AutoFixMarkResolved: false), NullLogger.Instance);
        await vmA.ReadReportsAsync([path]);
        vmA.ProjectIssues.Single().WallGroup = ClashWallGroup.Cut;
        hostA.RaisedRequests.Clear();

        vmA.AutoFixCommand.Execute(null);

        Assert.Null(hostA.LastConfirmedAutoFixPlan);
        Assert.False(vmA.IsAutoFixRunning);
        Assert.Equal(ClashMessageSeverity.Warning, vmA.StatusSeverity);
        Assert.Contains("группировки", vmA.StatusText);

        // Part B: waiting links summary pending.
        FakeHost hostB = EditableHost();
        hostB.IsRequestQueued = true;
        var vmB = new ClashReviewViewModel(hostB, new ClashOpeningSettings(AutoFixMarkResolved: false), NullLogger.Instance);
        await vmB.ReadReportsAsync([path]);
        hostB.RaiseListPlacementCompleted(Assert.Single(hostB.GroupedTests));
        hostB.IsRequestQueued = false;
        vmB.ProjectIssues.Single().WallGroup = ClashWallGroup.Cut;
        hostB.RaisedRequests.Clear();

        vmB.AutoFixCommand.Execute(null);

        Assert.Null(hostB.LastConfirmedAutoFixPlan);
        Assert.False(vmB.IsAutoFixRunning);
        Assert.Equal(ClashMessageSeverity.Warning, vmB.StatusSeverity);
        Assert.Equal("Дождитесь обновления связей.", vmB.StatusText);
    }

    [Fact]
    public async Task BatchSaveBlocksSelectionPreviewAndAutoFixSummarySurvivesFollowingPreview()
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

        ClashIssue c1 = vm.ProjectIssues.Single(i => i.Name == "C1");
        vm.SetSelection([c1], c1);
        host.RaisedRequests.Clear();

        vm.AutoFixCommand.Execute(null);
        var step0 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step0.Issue, ClashFixOutcome.Created, "ok", ReadyToResolve: true),
        });

        var postedDuringSave = new List<Action>();
        host.Dispatch = action => postedDuringSave.Add(action);
        var step1 = Assert.IsType<ClashPaneAutoFixStep>(host.RaisedRequests[^1].Request);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false)
        {
            AutoFixStep = new ClashAutoFixStepResult(step1.Issue, ClashFixOutcome.Failed, "boom"),
        });

        // Batch resolution save is still in flight: selection preview must not be queued.
        host.RaisedRequests.Clear();
        vm.SetSelection([c1], c1);
        vm.UpdateProgress();
        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPanePreview);

        // Wait until SaveRows finishes and posts CompleteResolution back.
        while (postedDuringSave.Count < 2)
        {
            await Task.Delay(5);
        }
        host.Dispatch = action => action();
        foreach (Action action in postedDuringSave)
        {
            action();
        }
        await vm.PendingResolution;

        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
        Assert.Contains("Автоисправление завершено", vm.StatusText);

        // A following preview update with a warning status must not overwrite the AutoFix summary or lower its severity.
        vm.ApplyUpdate(new ClashPaneUpdate("Предупреждение предпросмотра", null, true)
        {
            Severity = ClashMessageSeverity.Warning,
        });
        Assert.Contains("Автоисправление завершено", vm.StatusText);
        Assert.Equal(ClashMessageSeverity.Error, vm.StatusSeverity);
    }

    [Fact]
    public async Task DeferredClearHighlightDoesNotInterruptRunningAutoFix()
    {
        using var temp = new TempDirectory();
        string path = WriteReport(
            temp.Create(),
            "report.html",
            ("C1", ClashStatus.New, 10, 101),
            ("C2", ClashStatus.New, 20, 201));

        var (vm, host) = await CreateLoadedVmAsync(
            path,
            new ClashOpeningSettings(AutoFixMarkResolved: false),
            wallGroupsByLocalId: new Dictionary<long, ClashWallGroup> { [10] = ClashWallGroup.Cut, [20] = ClashWallGroup.Cut });

        ClashIssue c1 = vm.ProjectIssues.Single(i => i.Name == "C1");
        host.CanResolveResult = true;
        host.HasPendingClear = true;

        var posted = new List<Action>();
        host.Dispatch = action => posted.Add(action);
        vm.ApplyUpdate(new ClashPaneUpdate(null, null, false, ResolveIssue: c1));

        while (posted.Count == 0)
        {
            await Task.Delay(5);
        }
        // First posted callback runs CompleteResolution, which posts the deferred ClashPaneClearHighlight.
        Action completeResolution = posted[0];
        posted.Clear();
        completeResolution();
        await vm.PendingResolution;

        Assert.Single(posted);
        Action deferredClear = posted[0];

        // Start AutoFix before the deferred clear callback executes.
        host.Dispatch = action => action();
        host.RaisedRequests.Clear();
        vm.AutoFixCommand.Execute(null);
        Assert.True(vm.IsAutoFixRunning);

        deferredClear();

        Assert.DoesNotContain(host.RaisedRequests, r => r.Request is ClashPaneClearHighlight);
    }
}
