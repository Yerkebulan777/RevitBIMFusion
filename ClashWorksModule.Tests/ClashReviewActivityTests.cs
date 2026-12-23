using ClashWorksModule.Core;
using ClashWorksModule.Ui;
using Xunit;

namespace ClashWorksModule.Tests;

// What the review window waits for: which request may still start, and what the progress line names meanwhile.
public sealed class ClashReviewActivityTests
{
    private static readonly ClashOpeningSettings Settings = new();
    private static readonly ClashIssue C1 = new("C1", "G", ClashStatus.New, "", null, null, null);
    private static readonly ClashPaneFocus Zoom = new(C1, @"C:\report.html", Settings);
    private static readonly ClashPanePreview Preview = new(C1, Settings);

    [Theory]
    [InlineData("idle", "free", "", false)]
    [InlineData("idle", "free", "SupersedePreview", false)]
    [InlineData("idle", "queued", "", true)]
    [InlineData("idle", "queued", "SupersedePreview", true)] // the host cannot replace what is queued
    [InlineData("idle", "supersedable", "", true)]
    [InlineData("idle", "supersedable", "SupersedePreview", false)]
    [InlineData("reading", "free", "", false)] // a report being read is no reason to wait: it replaces the old ones when done
    [InlineData("reading", "supersedable", "SupersedePreview", false)]
    [InlineData("search", "free", "SupersedePreview", true)]
    [InlineData("button", "free", "SupersedePreview", true)]
    [InlineData("button", "free", "SupersedePreview+DuringAutoMark", true)]
    [InlineData("automark", "free", "SupersedePreview", true)]
    [InlineData("automark", "free", "SupersedePreview+DuringAutoMark", false)] // a zoom need not wait for the automatic mark
    [InlineData("batch", "free", "SupersedePreview+DuringAutoMark", true)]
    [InlineData("autofix", "free", "SupersedePreview+DuringAutoMark", true)]
    public void ARequestWaitsForEachThingTheWindowOrRevitIsBusyWith(string state, string queue, string tolerances, bool busy)
    {
        ClashReviewActivity activity = In(state, () => { });

        Assert.Equal(busy, activity.IsBusy(Queue(queue), Tolerance(tolerances)));
    }

    [Theory]
    [InlineData("reading", "free", "Чтение report.html…")]
    [InlineData("search", "free", "Поиск связей…")]
    [InlineData("batch", "free", "Запись статусов в отчёт…")]
    [InlineData("button", "free", null)] // a button's own write is not a stage
    [InlineData("automark", "free", null)]
    [InlineData("autofix", "free", "Автоисправление: 1 из 2 · C1…")]
    [InlineData("reading", "queued", "Чтение report.html…")] // the window's own work is named before what Revit has queued
    public void TheLineNamesTheWorkOfTheWindowFirst(string state, string queue, string? caption) =>
        Assert.Equal(caption, In(state, () => { }).StageCaption(Queue(queue), hasReport: false));

    [Fact]
    public void CancellingAutoFixIsNamedAtOnce()
    {
        var session = Session();
        var activity = new ClashReviewActivity(() => { });
        activity.BeginAutoFix(session);

        session.CancelRequested = true;

        Assert.Equal("Остановка автоисправления…", activity.StageCaption(Queue("free"), hasReport: false));
    }

    [Theory]
    [InlineData("focus", "Показ коллизии в 3D…")]
    [InlineData("resolve", "Проверка коллизии…")]
    [InlineData("execute", "Исправление коллизии…")]
    [InlineData("resolveOnly", "Запись статуса коллизии…")]
    [InlineData("section", "Загрузка связей секции…")]
    [InlineData("links", "Обновление связей: 2…")]
    [InlineData("found", "Подключение связей…")]
    [InlineData("step", "Автоисправление: C1…")]
    [InlineData("refresh", "Обновление вида…")]
    [InlineData("clear", "Снятие подсветки…")]
    [InlineData("unknown", "Выполнение операции Revit…")]
    public void AQueuedRequestIsNamedByWhatItDoes(string kind, string caption)
    {
        var queued = new ClashQueueState(true, false, Request(kind));

        Assert.Equal(caption, In("idle", () => { }).StageCaption(queued, hasReport: false));
    }

    [Fact]
    public void AnAwaitedSelectionCheckLeavesTheGridFree()
    {
        var activity = new ClashReviewActivity(() => { });

        // Not awaited any more: the report was switched while the check was still queued.
        Assert.Equal("Подготовка предпросмотра…", activity.StageCaption(Queue("supersedable"), hasReport: false));

        activity.AwaitSelectionPreview(Preview);

        Assert.Null(activity.StageCaption(Queue("supersedable"), hasReport: false));
    }

    [Fact]
    public void GroupingIsNamedOnlyWithAReportAndScanningAlways()
    {
        ClashReviewActivity activity = In("idle", () => { });

        Assert.Equal("Группировка коллизий…", activity.StageCaption(new ClashQueueState(false, false, null, IsGroupingPending: true), hasReport: true));
        Assert.Null(activity.StageCaption(new ClashQueueState(false, false, null, IsGroupingPending: true), hasReport: false));
        Assert.Equal("Сканирование стен и перекрытий…", activity.StageCaption(new ClashQueueState(false, false, null, IsWallScanPending: true), hasReport: false));
    }

    [Fact]
    public void EveryChangeOfTheStageIsReportedOnce()
    {
        int changes = 0;
        var activity = new ClashReviewActivity(() => changes++);
        object search = new();

        activity.BeginReading("r");
        activity.EndReading();
        activity.BeginLinkSearch(search);
        activity.BeginStatusWrite(ClashStatusWriteKind.Button);
        activity.EndStatusWrite();
        activity.BeginAutoFix(Session());
        activity.EndAutoFix();
        activity.AwaitSelectionPreview(Preview);
        activity.ForgetSelectionPreview();
        Assert.Equal(9, changes);

        activity.BeginLinkSearch(search);
        changes = 0;
        // The result of a search that was dropped or replaced changes nothing.
        Assert.False(activity.EndLinkSearch(new object()));
        Assert.Equal(0, changes);
        Assert.True(activity.EndLinkSearch(search));
        Assert.Equal(1, changes);
        activity.BeginLinkSearch(search);
        activity.DropLinkSearch();
        Assert.Equal(3, changes);
    }

    private static ClashWaitTolerance Tolerance(string names) =>
        names.Split('+', StringSplitOptions.RemoveEmptyEntries)
            .Select(Enum.Parse<ClashWaitTolerance>)
            .Aggregate(ClashWaitTolerance.None, (current, tolerance) => current | tolerance);

    private static ClashQueueState Queue(string queue) => queue switch
    {
        "free" => new ClashQueueState(false, false, null),
        "queued" => new ClashQueueState(true, false, Zoom),
        "supersedable" => new ClashQueueState(true, true, Preview),
        _ => throw new ArgumentOutOfRangeException(nameof(queue)),
    };

    private static ClashPaneRequest? Request(string kind) => kind switch
    {
        "focus" => Zoom,
        "resolve" => new ClashPaneResolve(C1),
        "execute" => new ClashPaneExecute([C1], Settings),
        "resolveOnly" => new ClashPaneExecute([C1], Settings) { ResolveOnly = true },
        "section" => new ClashPaneLoadLinks([], @"C:\report.html", "summary"),
        "links" => new ClashPaneLoadLinks([[], []], @"C:\report.html", "summary"),
        "found" => new ClashPaneLoadLinks([], @"C:\report.html", "summary") { LinkFiles = new Dictionary<ClashElement, string[]>() },
        "step" => new ClashPaneAutoFixStep(C1, Settings, true),
        "refresh" => new ClashPaneRefreshView(),
        "clear" => new ClashPaneClearHighlight(),
        // Only the host's flag says that something is queued.
        _ => null,
    };

    private static ClashAutoFixSession Session() =>
        new([C1, new ClashIssue("C2", "G", ClashStatus.New, "", null, null, null)], @"C:\report.html", [], Settings, new ClashWallGroupSettings());

    private static ClashReviewActivity In(string state, Action changed)
    {
        var activity = new ClashReviewActivity(changed);
        switch (state)
        {
            case "reading":
                activity.BeginReading("Чтение report.html…");
                break;
            case "search":
                activity.BeginLinkSearch(new object());
                break;
            case "button":
                activity.BeginStatusWrite(ClashStatusWriteKind.Button);
                break;
            case "automark":
                activity.BeginStatusWrite(ClashStatusWriteKind.AutoMark);
                break;
            case "batch":
                activity.BeginStatusWrite(ClashStatusWriteKind.Batch);
                break;
            case "autofix":
                activity.BeginAutoFix(Session());
                break;
        }

        return activity;
    }
}
