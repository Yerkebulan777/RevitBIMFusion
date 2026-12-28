using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using ClashWorksModule.Revit;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.Windows.Threading;
using DocumentClosedEventArgs = Autodesk.Revit.DB.Events.DocumentClosedEventArgs;
using IdlingEventArgs = Autodesk.Revit.UI.Events.IdlingEventArgs;
using ViewActivatedEventArgs = Autodesk.Revit.UI.Events.ViewActivatedEventArgs;

namespace ClashWorksModule.Ui;

/// <summary>
/// The Revit side of the clash review window: the documents it works on, its external events and its handlers.
/// It maps the window's pure requests to Revit requests and raises them. The window's rules live in <see cref="ClashReviewViewModel"/>.
/// </summary>
internal sealed class ClashReviewHost : IClashReviewHost, IDisposable
{
    private readonly UIApplication _application;
    private readonly ILogger _logger;
    private readonly System.Windows.Window _ownerWindow;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly ClashFocusHandler _focusHandler;
    private readonly ExternalEvent _focusEvent;
    private readonly ClashListPlacementHandler _listPlacementHandler;
    private readonly ExternalEvent _listPlacementEvent;
    private readonly ClashWallScanHandler _wallScanHandler;
    private readonly ExternalEvent _wallScanEvent;
    private Document? _activeDocument;
    private Document? _importDocument;
    private Document? _reportDocument;
    private string? _reportModelPath;
    private bool _closed;

    public ClashReviewHost(UIApplication application, ILogger logger, System.Windows.Window ownerWindow)
    {
        _application = application;
        _logger = logger;
        _ownerWindow = ownerWindow;
        // The command runs after the model is already active, and no ViewActivated fires before the window's first press: seed the active document.
        _activeDocument = application.ActiveUIDocument?.Document is { IsValidObject: true, IsFamilyDocument: false } active ? active : null;
        _focusHandler = new ClashFocusHandler(OnFocusUpdate, OnLinkSearchRequested);
        _focusEvent = ExternalEvent.Create(_focusHandler);
        _listPlacementHandler = new ClashListPlacementHandler(OnWallScanCompleted);
        _listPlacementEvent = ExternalEvent.Create(_listPlacementHandler);
        _wallScanHandler = new ClashWallScanHandler(OnWallScanCompleted);
        _wallScanEvent = ExternalEvent.Create(_wallScanHandler);
        _application.ViewActivated += OnViewActivated;
        _application.Application.DocumentClosed += OnDocumentClosed;
        // Revit only permits event subscription changes inside an API callback.
        _application.Idling += DisposeFocusHandlerWhenIdle;
    }

    private void OnWallScanCompleted(ClashWallScanSnapshot? snapshot)
    {
        if (!_closed)
        {
            WallScanCompleted?.Invoke(snapshot);
        }
    }

    public event Action<ClashPaneUpdate>? FocusUpdated;
    public event Action<ClashWallScanSnapshot?>? WallScanCompleted;
    public event Action<ClashPaneRequest, ClashElement[], string?[]>? LinkSearchRequested;
    public event Action? ActiveDocumentChanged;
    public event Action? ReportDocumentReopened;

    public bool HasActiveDocument => _activeDocument is { IsValidObject: true };
    public bool IsReportDocumentActive => _reportDocument is { IsValidObject: true } report && report.Equals(_activeDocument);
    public bool IsReportDocumentValid => _reportDocument is { IsValidObject: true };
    public bool IsReportDocumentEditable => _reportDocument is { IsValidObject: true, IsReadOnly: false } report && report.Equals(_activeDocument);
    public bool IsImportDocumentValid => _importDocument is { IsValidObject: true };
    public bool IsRequestQueued => _focusHandler.Request is not null;
    public bool CanSupersedePending => _focusHandler.CanSupersedePendingRequest;
    public bool IsGroupingPending => _listPlacementHandler.Request is not null;
    public bool IsWallScanPending => _wallScanHandler.Request is not null;
    public ClashPaneRequest? QueuedRequest => ToPaneRequest(_focusHandler.Request);

    public bool HasPendingClear => _activeDocument is { IsValidObject: true } active && _focusHandler.Request is null && _focusHandler.HasPendingClear(active);

    public bool CanResolve(ClashIssue issue) =>
        IsReportDocumentActive && _reportDocument is { } report && _focusHandler.CanResolve(report, issue);

    public bool WasZoneZoomed(ClashIssue issue) =>
        IsReportDocumentActive && _reportDocument is { } report && _focusHandler.WasZoneZoomed(report, issue);

    public IReadOnlyList<string>? PickReportFiles()
    {
        var dialog = new OpenFileDialog { Filter = "Отчёт Navisworks (*.html;*.htm)|*.html;*.htm", Multiselect = true };
        return dialog.ShowDialog() == true ? dialog.FileNames : null;
    }

    public void BeginImport()
    {
        _importDocument = _activeDocument;
        OpenLog(ClashDocumentRole.Import);
    }

    public void BindReport()
    {
        _reportDocument = _importDocument;
        _reportModelPath = _reportDocument?.PathName;
    }

    public (string ModelName, string ModelPath, string? CentralPath) ImportProjectKey() =>
        _importDocument is { } document
            ? ClashFocusHandler.GetProjectKey(document)
            : throw new InvalidOperationException("No model is being imported.");

    // The module's own log is Documents\RevitBIMFusion\Logs\CLASH, reopened for the model.
    public void OpenLog(ClashDocumentRole role)
    {
        Document? document = role switch
        {
            ClashDocumentRole.Import => _importDocument,
            _ => _reportDocument,
        };
        if (document is not { IsValidObject: true })
        {
            return;
        }

        try
        {
            _ = ClashLog.Activate(document.Title);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Unlike a command, which lets a logger that cannot open fail it, the window goes on: its report import and resolution must survive that.
            _logger.LogError(ex, "Could not open the ClashWorks log for model {Model}", document.Title);
        }
    }

    public bool TryRaise(ClashPaneRequest request, bool allowSupersedePreview)
    {
        if (ToRevitRequest(request) is not { } revit)
        {
            return false;
        }

        bool superseding = allowSupersedePreview && _focusHandler.CanSupersedePendingRequest;
        ClashViewRequest? previous = _focusHandler.Request;
        if (previous is not null && !superseding)
        {
            return false;
        }
        _focusHandler.Request = revit;
        ExternalEventRequest status = _focusEvent.Raise();
        bool accepted = status is ExternalEventRequest.Accepted || (superseding && status is ExternalEventRequest.Pending);
        if (!accepted)
        {
            _focusHandler.Request = previous;
            _logger.LogWarning("ClashWorks {RequestType} was not accepted ({Status})", revit.GetType().Name, status);
        }
        return accepted;
    }

    public bool TryRaiseGrouping(IReadOnlyList<ClashTest> tests, (string ModelName, string ModelPath, string? CentralPath) projectKey)
    {
        if (_reportDocument is not { } document)
        {
            return false;
        }

        _listPlacementHandler.Request = (document, tests, projectKey);
        ExternalEventRequest status = _listPlacementEvent.Raise();
        if (status is ExternalEventRequest.Accepted or ExternalEventRequest.Pending)
        {
            return true;
        }

        _listPlacementHandler.Request = null;
        _logger.LogWarning("Clash list grouping request was not accepted ({Status})", status);
        return false;
    }

    public bool TryRaiseWallScan(ClashWallScanScope scope)
    {
        if (!IsReportDocumentActive || _reportDocument is not { IsValidObject: true } document)
        {
            return false;
        }

        _wallScanHandler.Request = (document, scope);
        ExternalEventRequest status = _wallScanEvent.Raise();
        if (status is ExternalEventRequest.Accepted or ExternalEventRequest.Pending)
        {
            return true;
        }

        _wallScanHandler.Request = null;
        _logger.LogWarning("Clash wall scan request was not accepted ({Status})", status);
        return false;
    }

    public bool TryResolve(ClashIssue issue, Func<bool> save) =>
        _reportDocument is { } document && _focusHandler.TryResolve(document, issue, save);

    public void ForgetUnresolvedLinks() => _focusHandler.ForgetUnresolvedLinks();

    public bool IsolateClash { set => _focusHandler.IsolateClash = value; }
    public bool HighlightClash { set => _focusHandler.HighlightClash = value; }

    public bool ConfirmAutoFix(ClashAutoFixPlan plan)
    {
        string message = plan.FormatConfirmationMessage();
        const string caption = "Автоисправление коллизий";
        System.Windows.MessageBoxResult answer = System.Windows.MessageBox.Show(
            _ownerWindow, message, caption, System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        return answer == System.Windows.MessageBoxResult.Yes;
    }

    public void SaveSettings(ClashOpeningSettings settings) => settings.Save();

    public void SaveWallGroupSettings(ClashWallGroupSettings settings) => settings.Save();

    public void Post(Action action) => _ = _dispatcher.BeginInvoke(action);

    public void Dispose()
    {
        // WPF closes the modeless window outside Revit's API context.
        _closed = true;
        _listPlacementHandler.Request = null;
        _wallScanHandler.Request = null;
        _focusHandler.Request = null;
    }

    private void DisposeFocusHandlerWhenIdle(object? sender, IdlingEventArgs args)
    {
        if (!_closed)
        {
            return;
        }

        _application.Idling -= DisposeFocusHandlerWhenIdle;
        _application.ViewActivated -= OnViewActivated;
        _application.Application.DocumentClosed -= OnDocumentClosed;
        _wallScanEvent.Dispose();
        _listPlacementEvent.Dispose();
        _focusEvent.Dispose();
        _focusHandler.Dispose();
        _logger.LogInformation("Clash review window closed and Revit handlers released");
    }

    private void OnViewActivated(object? sender, ViewActivatedEventArgs args)
    {
        if (_closed)
        {
            return;
        }

        Document? document = args.CurrentActiveView?.Document;
        _activeDocument = document is { IsValidObject: true, IsFamilyDocument: false } ? document : null;
        // A closed and reopened model is a new Document: without rebinding the report never matches it again.
        if (_reportDocument is { IsValidObject: false } && ClashReportModel.IsSamePath(_reportModelPath, _activeDocument?.PathName))
        {
            _reportDocument = _activeDocument;
            ReportDocumentReopened?.Invoke();
        }
        ActiveDocumentChanged?.Invoke();
    }

    private void OnDocumentClosed(object? sender, DocumentClosedEventArgs args)
    {
        _focusHandler.ClearClosedDocuments();
        if (!_closed && _activeDocument is { IsValidObject: false })
        {
            _activeDocument = null;
            ActiveDocumentChanged?.Invoke();
        }
    }

    private void OnFocusUpdate(ClashHandlerUpdate update) => FocusUpdated?.Invoke(ToPaneUpdate(update));

    private void OnLinkSearchRequested(ClashViewRequest request, ClashElement[] missing, string?[] anchorPaths)
    {
        if (ToPaneRequest(request) is { } pane)
        {
            LinkSearchRequested?.Invoke(pane, missing, anchorPaths);
        }
    }

    // Each request takes the document the window works on: the active one, or the report's model.
    private ClashViewRequest? ToRevitRequest(ClashPaneRequest request) => request switch
    {
        ClashPaneClearHighlight when _activeDocument is { } active => new ClashClearHighlightRequest(active),
        ClashPaneResolve resolve when _reportDocument is { } report => new ClashResolveRequest(report, resolve.Issue),
        ClashPaneFocus focus when _reportDocument is { } report =>
            new ClashFocusRequest(report, focus.Issue, focus.ReportPath, focus.Settings) { LinkFiles = focus.LinkFiles, ResolvedNeighbourIds = focus.ResolvedNeighbourIds },
        ClashPanePreview preview when _reportDocument is { } report => new ClashOpeningPreviewRequest(report, preview.Issue, preview.Settings),
        ClashPaneExecute execute when _reportDocument is { } report =>
            new ClashOpeningExecuteRequest(report, execute.Issues, execute.Settings) { ResolveOnly = execute.ResolveOnly },
        ClashPaneAutoFixStep step when _reportDocument is { } report =>
            new ClashAutoFixStepRequest(report, step.Issue, step.Settings, step.IsFirstStep, step.WallGroupSettings, step.IsCancelled),
        ClashPaneRefreshView when _activeDocument is { } active => new ClashRefreshViewRequest(active),
        ClashPaneApplyIsolation when _reportDocument is { } report => new ClashApplyIsolationRequest(report),
        ClashPaneApplyHighlight when _reportDocument is { } report => new ClashApplyHighlightRequest(report),
        ClashPaneLoadLinks links when _reportDocument is { } report =>
            new ClashLoadLinksRequest(report, links.Links, links.ReportPath, links.Summary) { LinkFiles = links.LinkFiles },
        _ => null,
    };

    private static ClashPaneRequest? ToPaneRequest(ClashViewRequest? request) => request switch
    {
        ClashClearHighlightRequest => new ClashPaneClearHighlight(),
        ClashResolveRequest resolve => new ClashPaneResolve(resolve.Issue),
        ClashFocusRequest focus => new ClashPaneFocus(focus.Issue, focus.ReportPath, focus.OpeningSettings) { LinkFiles = focus.LinkFiles, ResolvedNeighbourIds = focus.ResolvedNeighbourIds },
        ClashOpeningPreviewRequest preview => new ClashPanePreview(preview.Issue, preview.OpeningSettings),
        ClashOpeningExecuteRequest execute => new ClashPaneExecute(execute.Issues, execute.OpeningSettings) { ResolveOnly = execute.ResolveOnly },
        ClashAutoFixStepRequest step => new ClashPaneAutoFixStep(step.Issue, step.OpeningSettings, step.IsFirstStep, step.WallGroupSettings, step.IsCancelled),
        ClashRefreshViewRequest => new ClashPaneRefreshView(),
        ClashApplyIsolationRequest => new ClashPaneApplyIsolation(),
        ClashApplyHighlightRequest => new ClashPaneApplyHighlight(),
        ClashLoadLinksRequest links => new ClashPaneLoadLinks(links.Links, links.ReportPath, links.Summary) { LinkFiles = links.LinkFiles },
        _ => null,
    };

    private static ClashPaneUpdate ToPaneUpdate(ClashHandlerUpdate update) =>
        new(update.StatusMessage, ToPanelState(update.OpeningPreview), update.UpdateOpeningPreview, update.ResolveIssue)
        {
            RegroupList = update.RegroupList,
            MissingLinks = update.MissingLinks,
            ReplaceMissingLinks = update.ReplaceMissingLinks,
            Severity = update.Severity,
            AutoFixStep = update.AutoFixStep,
            DeferredLinksSummary = update.DeferredLinksSummary,
        };

    private static ClashOpeningPanelState? ToPanelState(ClashOpeningPreview? preview) => preview is null
        ? null
        : new ClashOpeningPanelState(preview.Issue, preview.IsWall, preview.SummaryText, preview.ButtonLabel,
            preview.CanExecute, preview.AvailableSymbols, preview.Severity, preview.Kind, preview.Forbidden);
}
