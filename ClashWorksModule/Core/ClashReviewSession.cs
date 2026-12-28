namespace ClashWorksModule.Core;

internal sealed class ClashReviewSession<TProject, TViewId>
    where TProject : notnull
    where TViewId : class
{
    private sealed record Preview(TViewId? ViewId, ClashIssue? LastIssue, ClashFocusMode LastMode)
    {
        public ClashIssue? VerifiedIssue { get; init; }
        public bool ZoomSucceeded { get; init; }
        public bool ClearPending { get; init; }
    }

    private readonly Dictionary<TProject, Preview> _previews = [];

    // A selection preview can verify all layers before a review view exists.
    public void SetClearIssue(TProject project, ClashIssue? issue)
    {
        if (_previews.TryGetValue(project, out Preview? preview))
        {
            if (!ReferenceEquals(preview.VerifiedIssue, issue))
            {
                _previews[project] = preview with { VerifiedIssue = issue };
            }
        }
        else if (issue is not null)
        {
            _previews[project] = new Preview(null, null, ClashFocusMode.LocalElement) { VerifiedIssue = issue };
        }
    }

    public sealed record Target(TViewId ActiveView, ClashIssue Issue, bool ForceZone = false);

    public string Show<TPrepared>(TProject project, Target target, Func<ClashFocusMode, (TViewId ViewId, TPrepared Preview)> prepare, Func<TPrepared, (bool Zoomed, string Message)> show)
    {
        var (activeView, issue, forceZone) = target;
        _previews.TryGetValue(project, out Preview? previous);
        Preview? continuing = previous is not null && IsActive(previous, activeView) ? previous : null;
        ClashFocusMode lastMode = continuing?.LastMode ?? ClashFocusMode.LocalElement;
        ClashFocusMode mode = forceZone ? ClashFocusMode.ClashZone : ClashFocusModes.Next(ReferenceEquals(continuing?.LastIssue, issue), lastMode);
        (TViewId viewId, TPrepared prepared) = prepare(mode);

        // The prepared view already shows new geometry. An earlier zoom can no longer authorize a write.
        var current = new Preview(viewId, continuing?.LastIssue, lastMode);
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
            _previews[project] = new Preview(preview.ViewId, null, ClashFocusMode.LocalElement) { ClearPending = preview.ClearPending };
        }
    }

    public bool CanResolve(TProject project, ClashIssue issue) => WhyNotResolvable(project, issue) is null;

    /// <summary>
    /// True while the last successful zoom shows this clash's zone (the second zoom); switching views keeps it true.
    /// Model edits and marking active require it. A verified clear row can be resolved without a zoom.
    /// </summary>
    public bool WasZoneZoomed(TProject project, ClashIssue issue) => WhyNotZoneZoomed(project, issue) is null;

    /// <summary>Why the clash cannot be marked resolved now; null when it can. The reason goes to the log.</summary>
    public string? WhyNotResolvable(TProject project, ClashIssue issue)
    {
        if (!issue.HasStatusCell)
        {
            return "the report row has no status cell of its own";
        }
        if (issue.Status == ClashStatus.Resolved)
        {
            return "already resolved";
        }
        if (_previews.TryGetValue(project, out Preview? preview) && ReferenceEquals(preview.VerifiedIssue, issue))
        {
            return null;
        }
        return WhyNotZoneZoomed(project, issue);
    }

    private string? WhyNotZoneZoomed(TProject project, ClashIssue issue)
    {
        if (!_previews.TryGetValue(project, out Preview? preview) || !ReferenceEquals(preview.LastIssue, issue))
        {
            return "the clash was not zoomed to";
        }
        if (!preview.ZoomSucceeded)
        {
            return "the zoom to the clash failed";
        }
        return preview.LastMode == ClashFocusMode.ClashZone ? null : "the clash zone was not zoomed to";
    }

    public bool TryResolve(TProject project, ClashIssue issue, Func<bool> save)
    {
        if (!CanResolve(project, issue) || !save())
        {
            return false;
        }

        issue.MarkedResolved = true;
        Preview preview = _previews[project];
        bool clearPending = preview.ClearPending || ReferenceEquals(preview.LastIssue, issue);
        _previews[project] = preview with { VerifiedIssue = null, ClearPending = clearPending };
        return true;
    }

    /// <summary>A resolved clash is still highlighted in the review view.</summary>
    public bool HasPendingClear(TProject project) =>
        _previews.TryGetValue(project, out Preview? preview) && preview.ClearPending;

    /// <summary>Hands out the review view to clear, once: a clear that failed would fail every later request.</summary>
    public bool TryTakePendingClear(TProject project, out TViewId? viewId)
    {
        viewId = null;
        if (!_previews.TryGetValue(project, out Preview? preview) || !preview.ClearPending)
        {
            return false;
        }

        _previews[project] = preview with { ClearPending = false };
        viewId = preview.ViewId;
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
        preview.ViewId is not null && EqualityComparer<TViewId>.Default.Equals(preview.ViewId, activeView);
}
