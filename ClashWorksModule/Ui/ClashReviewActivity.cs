namespace ClashWorksModule.Ui;

/// <summary>Which status write of the window is in flight.</summary>
internal enum ClashStatusWriteKind
{
    None,

    /// <summary>A button asked for it: «Активн.», «Создать» or «Исправлено».</summary>
    Button,

    /// <summary>The rules refused an opening: the clash goes to «Активн.» without a press.</summary>
    AutoMark,

    /// <summary>The statuses of a finished auto-fix run, written together.</summary>
    Batch,
}

/// <summary>What a new request still goes ahead under.</summary>
[Flags]
internal enum ClashWaitTolerance
{
    None = 0,

    /// <summary>A queued selection check is not the user's own request: the host replaces it.</summary>
    SupersedePreview = 1,

    /// <summary>The automatic mark «Активн.» need not hold back a zoom.</summary>
    DuringAutoMark = 2,
}

/// <summary>What the host has queued for the window, or still runs for it.</summary>
internal readonly record struct ClashQueueState(
    bool IsRequestQueued,
    bool CanSupersedePending,
    ClashPaneRequest? QueuedRequest,
    bool IsGroupingPending = false,
    bool IsWallScanPending = false);

/// <summary>
/// What the review window waits for. Revit takes one request at a time, and the window runs its own work one at a time
/// too: reading reports, searching links on disk, writing statuses into the report, auto-fix. This owns that state,
/// says whether a new request may start and names the stage of the progress line, so the two never disagree. Every
/// change of a stage is reported to the window, which rewrites the line.
/// </summary>
internal sealed class ClashReviewActivity(Action changed)
{
    /// <summary>The report file being read; its caption names the stage.</summary>
    public string? ReadingReport { get; private set; }

    /// <summary>Identifies the disk search in progress: a result whose token is no longer this one is discarded.</summary>
    public object? LinkSearch { get; private set; }

    public ClashAutoFixSession? AutoFix { get; private set; }

    public ClashStatusWriteKind StatusWrite { get; private set; }

    /// <summary>The selection check whose answer the window is waiting for.</summary>
    public ClashPanePreview? SelectionPreview { get; private set; }

    /// <summary>
    /// The report chosen while Revit was busy; its links are loaded once the queue is free. The progress line does not
    /// depend on it, so the window sets it itself.
    /// </summary>
    public string? WaitingLinksSummary { get; set; }

    public bool IsWritingStatus => StatusWrite != ClashStatusWriteKind.None;

    public bool IsWritingBatch => StatusWrite == ClashStatusWriteKind.Batch;

    public void BeginReading(string caption)
    {
        ReadingReport = caption;
        changed();
    }

    public void EndReading()
    {
        ReadingReport = null;
        changed();
    }

    public void BeginLinkSearch(object search)
    {
        LinkSearch = search;
        changed();
    }

    /// <summary>Ends the search when <paramref name="search"/> is the one in flight; false when its result is stale.</summary>
    public bool EndLinkSearch(object search)
    {
        if (!ReferenceEquals(LinkSearch, search))
        {
            return false;
        }

        DropLinkSearch();
        return true;
    }

    /// <summary>Forgets the search in flight, so its result is discarded when it comes.</summary>
    public void DropLinkSearch()
    {
        LinkSearch = null;
        changed();
    }

    public void BeginStatusWrite(ClashStatusWriteKind kind)
    {
        StatusWrite = kind;
        changed();
    }

    public void EndStatusWrite()
    {
        StatusWrite = ClashStatusWriteKind.None;
        changed();
    }

    public void BeginAutoFix(ClashAutoFixSession session)
    {
        AutoFix = session;
        changed();
    }

    public void EndAutoFix()
    {
        AutoFix = null;
        changed();
    }

    public void AwaitSelectionPreview(ClashPanePreview request)
    {
        SelectionPreview = request;
        changed();
    }

    public void ForgetSelectionPreview()
    {
        SelectionPreview = null;
        changed();
    }

    /// <summary>
    /// True while a new request has to wait. A status write is never interrupted, except by a zoom while the automatic
    /// mark is written; a queued selection check gives way to any request the host may raise over it.
    /// </summary>
    public bool IsBusy(ClashQueueState queue, ClashWaitTolerance tolerance) =>
        AutoFix is not null
        || (IsWritingStatus && !(tolerance.HasFlag(ClashWaitTolerance.DuringAutoMark) && StatusWrite == ClashStatusWriteKind.AutoMark))
        || LinkSearch is not null
        || (queue.IsRequestQueued && !(tolerance.HasFlag(ClashWaitTolerance.SupersedePreview) && queue.CanSupersedePending));

    /// <summary>
    /// The stage the progress line names; null when the window waits for nothing. Its own work comes first, then what
    /// Revit has queued.
    /// </summary>
    public string? StageCaption(ClashQueueState queue, bool hasReport)
    {
        if (AutoFix is { } session)
        {
            if (session.CancelRequested)
            {
                return "Остановка автоисправления…";
            }
            int shownIndex = Math.Min(session.CurrentIndex, session.Candidates.Count - 1);
            return $"Автоисправление: {shownIndex + 1} из {session.Candidates.Count} · {session.Candidates[shownIndex].Name}…";
        }
        if (IsWritingBatch)
        {
            return "Запись статусов в отчёт…";
        }
        if (ReadingReport is { } reading)
        {
            return reading;
        }
        if (LinkSearch is not null)
        {
            return "Поиск связей…";
        }

        return queue.QueuedRequest switch
        {
            ClashPaneLoadLinks { LinkFiles: null, Links.Length: 0 } => "Загрузка связей секции…",
            ClashPaneLoadLinks { LinkFiles: null } links => $"Обновление связей: {links.Links.Length}…",
            ClashPaneLoadLinks => "Подключение связей…",
            ClashPaneFocus => "Показ коллизии в 3D…",
            // A selection check must leave the grid available for double-click and multi-select.
            ClashPanePreview when SelectionPreview is not null => null,
            ClashPanePreview => "Подготовка предпросмотра…",
            ClashPaneExecute { ResolveOnly: true } => "Запись статуса коллизии…",
            ClashPaneExecute => "Исправление коллизии…",
            ClashPaneAutoFixStep step => $"Автоисправление: {step.Issue.Name}…",
            ClashPaneRefreshView => "Обновление вида…",
            ClashPaneApplyIsolation => "Изоляция вида…",
            ClashPaneApplyHighlight => "Обновление подкраски…",
            ClashPaneClearHighlight => "Снятие подсветки…",
            ClashPaneResolve => "Проверка коллизии…",
            _ when queue.IsRequestQueued => "Выполнение операции Revit…",
            _ when hasReport && queue.IsGroupingPending => "Группировка коллизий…",
            _ when queue.IsWallScanPending => "Сканирование стен и перекрытий…",
            _ => null,
        };
    }
}
