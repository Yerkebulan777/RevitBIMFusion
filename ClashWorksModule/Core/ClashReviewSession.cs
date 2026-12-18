namespace ClashWorksModule.Core;

internal sealed class ClashReviewSession<TProject, TViewId>
    where TProject : notnull
    where TViewId : class
{
    public sealed record OriginalView(TViewId Id, TViewId[] Selection);

    private sealed record Preview(TViewId ViewId, OriginalView Original, ClashIssue? LastIssue, ClashFocusMode LastMode)
    {
        public bool ZoomSucceeded { get; init; }
        public bool RestorePending { get; init; }
    }

    private readonly Dictionary<TProject, Preview> _previews = [];

    public string Show<TPrepared>(
        TProject project,
        TViewId activeView,
        ClashIssue issue,
        Func<TViewId[]> readSelection,
        Func<ClashFocusMode, (TViewId ViewId, TPrepared Preview)> prepare,
        Func<TPrepared, (bool Zoomed, string Message)> show)
    {
        _previews.TryGetValue(project, out Preview? previous);
        Preview? continuing = previous is not null && IsActive(previous, activeView) ? previous : null;
        ClashFocusMode lastMode = continuing?.LastMode ?? ClashFocusMode.LocalElement;
        ClashFocusMode mode = ClashFocusModes.Next(ReferenceEquals(continuing?.LastIssue, issue), lastMode);
        OriginalView original = continuing?.Original ?? new OriginalView(activeView, readSelection());
        (TViewId viewId, TPrepared prepared) = prepare(mode);

        // The prepared view already shows new geometry. An earlier zoom can no longer authorize a write.
        var current = new Preview(viewId, original, continuing?.LastIssue, lastMode);
        _previews[project] = current;
        (bool zoomed, string message) = show(prepared);
        if (zoomed)
        {
            _previews[project] = current with { LastIssue = issue, LastMode = mode, ZoomSucceeded = true };
        }

        return message;
    }

    public void InvalidateFocus(TProject project)
    {
        if (_previews.TryGetValue(project, out Preview? preview))
        {
            _previews[project] = preview with { LastIssue = null, LastMode = ClashFocusMode.LocalElement, ZoomSucceeded = false };
        }
    }

    public bool CanResolve(TProject project, TViewId activeView, ClashIssue issue) =>
        WhyNotResolvable(project, activeView, issue) is null;

    /// <summary>Why the clash cannot be marked resolved on this view now; null when it can. The reason goes to the log.</summary>
    public string? WhyNotResolvable(TProject project, TViewId activeView, ClashIssue issue)
    {
        if (!issue.HasStatusCell)
        {
            return "the report row has no status cell of its own";
        }
        if (issue.Status == ClashStatus.Resolved)
        {
            return "already resolved";
        }
        if (!_previews.TryGetValue(project, out Preview? preview) || !ReferenceEquals(preview.LastIssue, issue))
        {
            return "the clash was not zoomed to";
        }
        if (!preview.ZoomSucceeded)
        {
            return "the zoom to the clash failed";
        }
        return IsActive(preview, activeView) ? null : "the review view is not active";
    }

    public bool TryResolve(TProject project, TViewId activeView, ClashIssue issue, Func<bool> save)
    {
        if (!CanResolve(project, activeView, issue) || !save())
        {
            return false;
        }

        issue.MarkedResolved = true;
        _previews[project] = _previews[project] with { RestorePending = true };
        return true;
    }

    public bool HasPendingRestore(TProject project) =>
        _previews.TryGetValue(project, out Preview? preview) && preview.RestorePending;

    public bool TryRestore(TProject project, TViewId activeView, Action<TViewId, OriginalView?> restore)
    {
        if (!_previews.TryGetValue(project, out Preview? preview) || !preview.RestorePending)
        {
            return false;
        }

        restore(preview.ViewId, IsActive(preview, activeView) ? preview.Original : null);
        _ = _previews.Remove(project);
        return true;
    }

    public TProject[] RemoveClosedProjects(Func<TProject, bool> isClosed)
    {
        TProject[] closed = _previews.Keys.Where(isClosed).ToArray();
        foreach (TProject project in closed)
        {
            _ = _previews.Remove(project);
        }

        return closed;
    }

    private static bool IsActive(Preview preview, TViewId activeView) =>
        EqualityComparer<TViewId>.Default.Equals(preview.ViewId, activeView);
}
