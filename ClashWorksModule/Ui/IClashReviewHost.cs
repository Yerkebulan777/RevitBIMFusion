using ClashWorksModule.Core;

namespace ClashWorksModule.Ui;

/// <summary>Which open model a log belongs to: the one a report import started in or the one a loaded report belongs to.</summary>
internal enum ClashDocumentRole
{
    Import,
    Report,
}

/// <summary>
/// Revit work the window asks for, without its document. <see cref="ClashReviewHost"/> adds the document and raises the Revit request.
/// The records mirror the Revit requests field for field, so the window can compare and raise them again.
/// </summary>
internal abstract record ClashPaneRequest
{
    /// <summary>Files found by the disk search for links that Manage Links does not list.</summary>
    public IReadOnlyDictionary<ClashElement, string[]>? LinkFiles { get; init; }
}

internal sealed record ClashPaneClearHighlight : ClashPaneRequest;
internal sealed record ClashPaneResolve(ClashIssue Issue) : ClashPaneRequest;

/// <summary>Zooms the 3D view to one clash.</summary>
internal sealed record ClashPaneFocus(ClashIssue Issue, string ReportPath, ClashOpeningSettings Settings) : ClashPaneRequest
{
    public long[] ResolvedNeighbourIds { get; init; } = [];
}

/// <summary>Previews the task or opening that would serve one clash.</summary>
internal sealed record ClashPanePreview(ClashIssue Issue, ClashOpeningSettings Settings) : ClashPaneRequest;

/// <summary>Creates or updates the task or opening for the selected clashes.</summary>
internal sealed record ClashPaneExecute(IReadOnlyList<ClashIssue> Issues, ClashOpeningSettings Settings) : ClashPaneRequest
{
    /// <summary>The task or opening is already in place, so the press only marks the report entry resolved.</summary>
    public bool ResolveOnly { get; init; }
}

/// <summary>Runs one clash of a batch auto-fix session.</summary>
internal sealed record ClashPaneAutoFixStep(
    ClashIssue Issue,
    ClashOpeningSettings Settings,
    bool IsFirstStep,
    ClashWallGroupSettings? WallGroupSettings = null,
    Func<bool>? IsCancelled = null) : ClashPaneRequest;

/// <summary>Refreshes the active view once after a batch auto-fix run modified the model.</summary>
internal sealed record ClashPaneRefreshView : ClashPaneRequest;

/// <summary>Applies or lifts the isolation on the view of the last zoom.</summary>
internal sealed record ClashPaneApplyIsolation : ClashPaneRequest;
internal sealed record ClashPaneApplyHighlight : ClashPaneRequest;

/// <summary>Loads the report's links, or the links that the disk search still has to find.</summary>
internal sealed record ClashPaneLoadLinks(ClashElement[][] Links, string ReportPath, string Summary) : ClashPaneRequest;

/// <summary>What a Revit focus handler reports back to the panel.</summary>
internal sealed record ClashPaneUpdate(
    string? StatusMessage,
    ClashOpeningPanelState? OpeningPreview,
    bool UpdateOpeningPreview,
    ClashIssue? ResolveIssue = null)
{
    public bool RegroupList { get; init; }
    public ClashElement[]? MissingLinks { get; init; }
    public bool ReplaceMissingLinks { get; init; }
    public ClashMessageSeverity Severity { get; init; }
    public ClashAutoFixStepResult? AutoFixStep { get; init; }
    public string? DeferredLinksSummary { get; init; }
}

/// <summary>The task or opening preview that the panel shows, without Revit objects.</summary>
internal sealed record ClashOpeningPanelState(
    ClashIssue Issue,
    bool IsWall,
    string SummaryText,
    string ButtonLabel,
    bool CanExecute,
    string[] AvailableSymbols,
    ClashMessageSeverity Severity = ClashMessageSeverity.Info,
    ClashPreviewKind Kind = ClashPreviewKind.Placement,
    bool Forbidden = false);

/// <summary>
/// What <see cref="ClashReviewViewModel"/> needs from Revit and from the UI thread. The events come from Revit's thread;
/// the other members are called from the panel's rules. Tests implement this with a fake.
/// </summary>
internal interface IClashReviewHost
{
    public event Action<ClashPaneUpdate>? FocusUpdated;
    public event Action<ClashWallScanSnapshot?>? WallScanCompleted;
    public event Action<ClashPaneRequest, ClashElement[], string?[]>? LinkSearchRequested;
    public event Action? ActiveDocumentChanged;
    public event Action? ReportDocumentReopened;

    public bool HasActiveDocument { get; }

    /// <summary>The report's model is valid and is the document of the active view.</summary>
    public bool IsReportDocumentActive { get; }
    public bool IsReportDocumentValid { get; }

    /// <summary>The report's model is active and writable.</summary>
    public bool IsReportDocumentEditable { get; }
    public bool IsImportDocumentValid { get; }

    /// <summary>A view request is waiting for Revit.</summary>
    public bool IsRequestQueued { get; }
    public bool CanSupersedePending { get; }
    public bool IsGroupingPending { get; }
    public bool IsWallScanPending { get; }
    public bool HasPendingClear { get; }

    /// <summary>The queued view request, or null.</summary>
    public ClashPaneRequest? QueuedRequest { get; }
    public bool CanResolve(ClashIssue issue);
    public bool WasZoneZoomed(ClashIssue issue);

    public IReadOnlyList<string>? PickReportFiles();
    public void BeginImport();
    public void BindReport();
    public (string ModelName, string ModelPath, string? CentralPath) ImportProjectKey();
    public void OpenLog(ClashDocumentRole role);
    public bool TryRaise(ClashPaneRequest request, bool allowSupersedePreview);
    public bool TryRaiseGrouping(IReadOnlyList<ClashTest> tests, (string ModelName, string ModelPath, string? CentralPath) projectKey);
    public bool TryRaiseWallScan(ClashWallScanScope scope);
    public bool TryResolve(ClashIssue issue, Func<bool> save);
    public void ForgetUnresolvedLinks();
    public bool IsolateClash { set; }
    public bool HighlightClash { set; }
    public bool ConfirmAutoFix(ClashAutoFixPlan plan);
    public void SaveSettings(ClashOpeningSettings settings);
    public void SaveWallGroupSettings(ClashWallGroupSettings settings);

    /// <summary>Runs an action on the UI thread, where Revit may be called from the panel's continuations.</summary>
    public void Post(Action action);
}
