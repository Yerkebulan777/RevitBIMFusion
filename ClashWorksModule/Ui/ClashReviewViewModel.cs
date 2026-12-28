using ClashWorksModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;

namespace ClashWorksModule.Ui;

/// <summary>One link model in the window's list of links taking part in the check.</summary>
internal sealed record ClashLinkRow(string Name, string StateText, ClashMessageSeverity Severity);

/// <summary>
/// Rules and state of the clash review window. It holds no WPF control and no Revit object: Revit work goes through
/// <see cref="IClashReviewHost"/>, so the rules run in unit tests. The view binds to the properties and commands.
/// </summary>
internal sealed class ClashReviewViewModel : ObservableObject
{
    private const string AutoSymbolLabel = "Авто";
    private const string DefaultSymbolLabel = "Тип семейства";
    private const string DefaultSymbolToolTip = "Выберите одну коллизию в режиме задания, чтобы выбрать тип семейства («Авто» — по разделу модели)";
    private const string ActiveSymbolToolTip = "Тип задания для выбранной конструкции («Авто» — по разделу модели)";
    private const string DefaultOpeningToolTip = "Для пересечения со стеной или плитой";
    // The tooltip while the opening button only marks the report entry: a press resolves the clash.
    private const string ResolvedInPlaceToolTip = "Уже сделано: нажмите, чтобы отметить «Исправлено»";
    private const string ImportFailedStatus = "Не удалось загрузить отчёт. Подробности в журнале.";
    private const string SettingsRangeMessage = "Допустимо: от 0 до 10000, шаг размера от 1 мм, дубликат 50–100 %, мин. диагональ не больше макс.";
    private const string ZoneZoomToolTip = "Откройте строку ещё раз, чтобы приблизить коллизию";
    private const string IsolateToolTipText = "Оставить на виде элементы открытой коллизии и локальные элементы в радиусе трёх «Порогов объединения» от точки коллизии";
    private const string MarkActiveText = "Сделать активной";
    private const string UnmarkActiveText = "Снять активность";
    private const string BlockedText = "Статус «Активн.», «Проанализировано» или «Подтверждено»: исправление заблокировано.";
    private const string IdleStatus = "Откройте модель и загрузите HTML-отчёт.";

    private static readonly ClashOpeningSettings _defaultOpeningSettings = new();

    private readonly IClashReviewHost _host;
    private readonly ILogger _logger;
    private readonly ClashReportStatusWriter _statusWriter;
    private readonly RelayCommand _resolveCommand;
    private readonly RelayCommand _openingCommand;
    private readonly RelayCommand _activeCommand;
    private readonly RelayCommand _autoFixCommand;
    private readonly RelayCommand _cancelAutoFixCommand;
    private readonly RelayCommand _resetSettingsCommand;
    private ClashOpeningSettings _openingSettings;
    private ClashWallGroupSettings _wallGroupSettings;
    private ClashOpeningPanelState? _openingPreview;
    // Outlives the preview, so the mode list and the button do not flicker while a changed limit recalculates the same clash.
    private ClashOpeningPanelState? _wallFixPreview;
    private readonly List<ClashOpeningPanelState> _selectionPreviews = [];
    // Refusals waiting for the other selected rows, so the report is rewritten once for all of them.
    private readonly List<(string ReportPath, ClashIssue Issue, string Reason)> _refusals = [];
    private bool _retrySelectionPreview;
    private bool _updatingSettingsUi;
    private bool _selectionBusy;
    private (string Text, ClashMessageSeverity Severity)? _resolvedNotice;
    private Task _resolution = Task.CompletedTask;
    // What the window waits for: its own work and the answer of a selection check.
    private readonly ClashReviewActivity _activity;

    // The report files one import loaded; the choice list shows them, the fields below mirror the selected one.
    private readonly List<LoadedReport> _reports = [];
    private LoadedReport? _currentReport;

    // Set while the choice list is being replaced, so the refresh's pushes do not switch the report.
    private bool _updatingReportChoice;

    private bool _resolveEnabled;
    private bool _openingEnabled;
    private bool _activeEnabled;
    private bool _autoFixEnabled;
    private bool _isAutoFixRunning;
    private bool _isAutoFixCancelling;
    private int _progressValue;
    private int _progressMaximum = 1;
    private bool _autoFixMarkResolved = true;
    private string _activeButtonText = MarkActiveText;
    private bool _isSelectedActive;
    private string? _reportPath;
    private IReadOnlyList<ClashTest> _reportTests = [];
    private IReadOnlyList<ClashTest>? _indexedTests;
    private readonly Dictionary<ClashIssue, ClashTest> _testByIssue = new(new SameRow());
    private (string ModelName, string ModelPath, string? CentralPath)? _projectKey;

    // The selected report's issues in report order; null until a report is shown.
    private ClashIssue[]? _projectIssues;
    private ClashIssue[] _selected = [];
    private ClashIssue? _current;

    // Posted callbacks check it: after the window closes the host is disposed and must not raise again.
    private volatile bool _closed;

    private string _statusText = IdleStatus;
    private ClashMessageSeverity _statusSeverity;
    private string[] _reportFileChoices = [];
    private string _issueCountText = "";
    private bool _showNew = true;
    private bool _showActive = true;
    private bool _showReviewed = true;
    private bool _showApproved;
    private bool _showResolved;
    private bool _showWallCut = true;
    private bool _showWallSkip = true;
    private bool _showWallManual = true;
    private bool _hasWallClashes;
    private string _wallGroupsSummaryText = "Не настроено";
    private bool _hasUnassignedWallPrefixes;
    private string _progressText = "";
    private bool _progressActive;
    private string _openingSummaryText = "";
    private bool _openingSummaryVisible;
    private ClashMessageSeverity _openingSummarySeverity;
    private string _openingButtonText = "";
    private string _openingToolTip = DefaultOpeningToolTip;
    private bool _isFixPanelOpen;
    private bool _isolateClash;
    private bool _highlightClash = true;
    private bool _isolateClashEnabled;
    private string _isolateToolTip = IsolateToolTipText + " " + ZoneZoomToolTip;
    private int _localHostModeIndex;
    private bool _localHostModeEnabled = true;
    private string _pipeClearanceText = "";
    private string _ductClearanceText = "";
    private string _trayClearanceText = "";
    private string _sizeStepText = "";
    private string _elevationStepText = "";
    private string _mergeGapText = "";
    private string _maxTrimText = "";
    private string _maxOpeningDiagonalText = "";
    private string _minOpeningDiagonalText = "";
    private string _wallEdgeMarginText = "";
    private string _floorEdgeMarginText = "";
    private string _maxExcessFactorText = "";
    private string _minHostThicknessText = "";
    private string _duplicatePercentText = "";
    private bool _hasSettingsError;
    private bool _settingsSaveFailed;
    private string _settingsErrorText = "";
    private string[] _symbolChoices = [AutoSymbolLabel];
    private string? _selectedSymbol = AutoSymbolLabel;
    private bool _symbolChoiceEnabled;
    private string _symbolChoiceLabel = DefaultSymbolLabel;
    private string _symbolChoiceToolTip = DefaultSymbolToolTip;

    public ClashReviewViewModel(
        IClashReviewHost host,
        ClashOpeningSettings settings,
        ILogger logger,
        ClashWallGroupSettings? wallGroupSettings = null)
    {
        _host = host;
        _logger = logger;
        _statusWriter = new ClashReportStatusWriter(host.Post, logger);
        _activity = new ClashReviewActivity(ActivityChanged);
        _openingSettings = settings;
        _wallGroupSettings = wallGroupSettings ?? new ClashWallGroupSettings();
        _resolveCommand = new RelayCommand(ResolveIssue, () => _resolveEnabled);
        _openingCommand = new RelayCommand(ExecuteOpening, () => _openingEnabled);
        _autoFixCommand = new RelayCommand(StartAutoFix, () => _autoFixEnabled);
        _cancelAutoFixCommand = new RelayCommand(CancelAutoFix, () => _isAutoFixRunning && !_isAutoFixCancelling);
        OpenReportCommand = new RelayCommand(OpenReport);
        FocusCommand = new RelayCommand(FocusIssue);
        ResolveCommand = _resolveCommand;
        OpeningCommand = _openingCommand;
        AutoFixCommand = _autoFixCommand;
        CancelAutoFixCommand = _cancelAutoFixCommand;
        _activeCommand = new RelayCommand(ToggleActive, () => _activeEnabled);
        ActiveCommand = _activeCommand;
        CommitSettingsCommand = new RelayCommand(() => TryCommitSettings());
        _resetSettingsCommand = new RelayCommand(ResetSettings, () => _openingSettings != _defaultOpeningSettings || _hasSettingsError);
        ResetSettingsCommand = _resetSettingsCommand;
        ApplySettingsToUi();
        UpdateWallGroupSummary();
        host.FocusUpdated += ApplyUpdate;
        host.WallScanCompleted += ApplyWallScan;
        host.LinkSearchRequested += OnLinkSearchRequested;
        host.ActiveDocumentChanged += OnActiveDocumentChanged;
        host.ReportDocumentReopened += OnReportDocumentReopened;
        UpdateActions();
    }

    /// <summary>The issue list must be rebuilt because a filter or the grouping changed.</summary>
    public event Action? IssuesRefreshRequested;

    /// <summary>The report's issues changed: the view creates its list over <see cref="ProjectIssues"/>.</summary>
    public event Action? ProjectIssuesChanged;

    /// <summary>The preview image of the single selected clash changed: a path, or null.</summary>
    public event Action<string?>? PreviewChanged;

    /// <summary>Blocked rows must leave the grid's selection.</summary>
    public event Action<ClashIssue[]>? DeselectRequested;

    /// <summary>Moves the grid's selection to this clash.</summary>
    public event Action<ClashIssue>? SelectIssueRequested;

    /// <summary>Notifies the open wall groups window when scan results, clash counts, or scan state change.</summary>
    public event Action<ClashWallScanSnapshot?, IReadOnlyDictionary<ClashGroupKey, int>?, bool>? WallScanUpdated;

    /// <summary>The rows in the order the grid shows them, used to pick the next clash after a resolve.</summary>
    public Func<IEnumerable<ClashIssue>>? VisibleIssueSource { get; set; }

    // What the host has queued, read when the window asks whether it may start something or what it waits for.
    private ClashQueueState Queue => new(_host.IsRequestQueued, _host.CanSupersedePending, _host.QueuedRequest, _host.IsGroupingPending, _host.IsWallScanPending);

    public ICommand OpenReportCommand { get; }
    public ICommand FocusCommand { get; }
    public ICommand ResolveCommand { get; }
    public ICommand OpeningCommand { get; }
    public ICommand ActiveCommand { get; }
    public ICommand AutoFixCommand { get; }
    public ICommand CancelAutoFixCommand { get; }
    public string ActiveButtonText { get => _activeButtonText; private set => Set(ref _activeButtonText, value); }
    public bool IsSelectedActive { get => _isSelectedActive; private set => Set(ref _isSelectedActive, value); }
    public ICommand CommitSettingsCommand { get; }
    public ICommand ResetSettingsCommand { get; }

    public ClashIssue[] ProjectIssues => _projectIssues ?? [];
    public bool HasListPlacement => _currentReport?.HasListPlacement == true;

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public ClashMessageSeverity StatusSeverity { get => _statusSeverity; private set => Set(ref _statusSeverity, value); }

    /// <summary>File names of the loaded reports, in the order the choice list shows them.</summary>
    public string[] ReportFileChoices { get => _reportFileChoices; private set => Set(ref _reportFileChoices, value); }

    public string ReportButtonText => _reports.Count == 0 ? "Открыть отчёт Navisworks…" : "Выгрузить текущий отчёт";

    public int SelectedReportIndex
    {
        get => _currentReport is null ? -1 : _reports.IndexOf(_currentReport);
        set
        {
            // The list refresh pushes -1 while its items change; only a real choice switches the report.
            if (_updatingReportChoice || value < 0 || value >= _reports.Count || value == SelectedReportIndex
                || _activity.AutoFix is not null || _activity.IsWritingBatch)
            {
                return;
            }

            (string summary, ClashMessageSeverity severity) = SelectReport(value);
            SetStatus(summary, severity);
            UpdateProgress();
        }
    }

    public string IssueCountText { get => _issueCountText; private set => Set(ref _issueCountText, value); }

    /// <summary>The link models the selected report checks against, with what the last link check found.</summary>
    public ClashLinkRow[] LinkRows { get => _linkRows; private set { if (Set(ref _linkRows, value)) { RaiseChanged(nameof(HasLinkRows)); } } }
    private ClashLinkRow[] _linkRows = [];
    public bool HasLinkRows => _linkRows.Length > 0;

    public bool ShowNew { get => _showNew; set => SetFilter(ref _showNew, value, nameof(HasCustomStatusFilter)); }
    public bool ShowActive { get => _showActive; set => SetFilter(ref _showActive, value, nameof(HasCustomStatusFilter)); }
    public bool ShowReviewed { get => _showReviewed; set => SetFilter(ref _showReviewed, value, nameof(HasCustomStatusFilter)); }
    public bool ShowApproved { get => _showApproved; set => SetFilter(ref _showApproved, value, nameof(HasCustomStatusFilter)); }
    public bool ShowResolved { get => _showResolved; set => SetFilter(ref _showResolved, value, nameof(HasCustomStatusFilter)); }
    public bool ShowWallCut { get => _showWallCut; set => SetFilter(ref _showWallCut, value, nameof(HasCustomWallGroupFilter)); }
    public bool ShowWallSkip { get => _showWallSkip; set => SetFilter(ref _showWallSkip, value, nameof(HasCustomWallGroupFilter)); }
    public bool ShowWallManual { get => _showWallManual; set => SetFilter(ref _showWallManual, value, nameof(HasCustomWallGroupFilter)); }
    public bool HasCustomStatusFilter => !(_showNew && _showActive && _showReviewed && !_showApproved && !_showResolved);
    public bool HasCustomWallGroupFilter => !(_showWallCut && _showWallSkip && _showWallManual);
    public bool HasWallClashes { get => _hasWallClashes; private set => Set(ref _hasWallClashes, value); }
    public string WallGroupsSummaryText { get => _wallGroupsSummaryText; private set => Set(ref _wallGroupsSummaryText, value); }
    public bool HasUnassignedWallPrefixes { get => _hasUnassignedWallPrefixes; private set => Set(ref _hasUnassignedWallPrefixes, value); }
    internal ClashWallGroupSettings WallGroupSettings => _wallGroupSettings;
    internal ClashWallScanSnapshot? LastWallScan => _currentReport?.WallScan;
    internal ClashWallScanSnapshot? InitialWallScanForWindow =>
        _projectKey is null || _host.IsReportDocumentActive ? LastWallScan : null;

    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public bool ProgressActive
    {
        get => _progressActive;
        private set
        {
            if (Set(ref _progressActive, value))
            {
                RaiseChanged(nameof(IsProgressIndeterminate));
            }
        }
    }
    public bool IsAutoFixRunning
    {
        get => _isAutoFixRunning;
        private set
        {
            if (Set(ref _isAutoFixRunning, value))
            {
                RaiseChanged(nameof(IsProgressIndeterminate));
                _cancelAutoFixCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public bool IsAutoFixCancelling
    {
        get => _isAutoFixCancelling;
        private set
        {
            if (Set(ref _isAutoFixCancelling, value))
            {
                _cancelAutoFixCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public bool IsProgressIndeterminate => ProgressActive && !IsAutoFixRunning;
    public int ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }
    public int ProgressMaximum { get => _progressMaximum; private set => Set(ref _progressMaximum, value); }
    public bool AutoFixMarkResolved
    {
        get => _autoFixMarkResolved;
        set
        {
            if (!Set(ref _autoFixMarkResolved, value) || _updatingSettingsUi)
            {
                return;
            }
            _openingSettings = _openingSettings with { AutoFixMarkResolved = value };
            SaveOpeningSettings();
            _resetSettingsCommand.RaiseCanExecuteChanged();
        }
    }
    internal bool NeedsPreviewRetry { get => _retrySelectionPreview; private set => Set(ref _retrySelectionPreview, value); }
    internal Task PendingResolution => _resolution;

    public string OpeningSummaryText { get => _openingSummaryText; private set => Set(ref _openingSummaryText, value); }
    public bool OpeningSummaryVisible { get => _openingSummaryVisible; private set => Set(ref _openingSummaryVisible, value); }
    public ClashMessageSeverity OpeningSummarySeverity { get => _openingSummarySeverity; private set => Set(ref _openingSummarySeverity, value); }
    public string OpeningButtonText { get => _openingButtonText; private set => Set(ref _openingButtonText, value); }
    public string OpeningToolTip { get => _openingToolTip; private set => Set(ref _openingToolTip, value); }

    public bool IsFixPanelOpen { get => _isFixPanelOpen; set => Set(ref _isFixPanelOpen, value); }

    /// <summary>The checkbox is off until the clash zone of a selected row is zoomed, like the correction buttons.</summary>
    public bool IsolateClashEnabled { get => _isolateClashEnabled; private set => Set(ref _isolateClashEnabled, value); }

    /// <summary>The zoom hint is shown only while the checkbox is off.</summary>
    public string IsolateToolTip { get => _isolateToolTip; private set => Set(ref _isolateToolTip, value); }

    public bool HighlightClash
    {
        get => _highlightClash;
        set
        {
            if (Set(ref _highlightClash, value))
            {
                _host.HighlightClash = value;
                RaiseView(new ClashPaneApplyHighlight(), "Подкраска изменится при следующем приближении.", allowSupersedePreview: true);
            }
        }
    }

    public bool IsolateClash
    {
        get => _isolateClash;
        set
        {
            if (Set(ref _isolateClash, value))
            {
                // The host keeps the value, so every later zoom honours it.
                _host.IsolateClash = value;
                // A background preview gives way, as to other presses; the update of this request asks for it again.
                RaiseView(new ClashPaneApplyIsolation(), "Изоляция применится при следующем приближении.", allowSupersedePreview: true);
            }
        }
    }

    public int LocalHostModeIndex
    {
        get => _localHostModeIndex;
        set
        {
            if (!Set(ref _localHostModeIndex, value) || _updatingSettingsUi)
            {
                return;
            }
            // Saved on its own: a wrong number in the limits window must not take the mode back with it.
            _openingSettings = _openingSettings with { LocalHostMode = value == 1 ? ClashOpeningMode.Task : ClashOpeningMode.Opening };
            SaveAndRefreshOpeningPreview();
        }
    }

    /// <summary>False for a wall pair: the list shows «Подрезка», and the saved mode stays for openings.</summary>
    public bool LocalHostModeEnabled { get => _localHostModeEnabled; private set => Set(ref _localHostModeEnabled, value); }

    public string PipeClearanceText { get => _pipeClearanceText; set => Set(ref _pipeClearanceText, value); }
    public string DuctClearanceText { get => _ductClearanceText; set => Set(ref _ductClearanceText, value); }
    public string TrayClearanceText { get => _trayClearanceText; set => Set(ref _trayClearanceText, value); }
    public string SizeStepText { get => _sizeStepText; set => Set(ref _sizeStepText, value); }
    public string ElevationStepText { get => _elevationStepText; set => Set(ref _elevationStepText, value); }
    public string MergeGapText { get => _mergeGapText; set => Set(ref _mergeGapText, value); }
    public string MaxTrimText { get => _maxTrimText; set => Set(ref _maxTrimText, value); }
    public string MaxOpeningDiagonalText { get => _maxOpeningDiagonalText; set => Set(ref _maxOpeningDiagonalText, value); }
    public string MinOpeningDiagonalText { get => _minOpeningDiagonalText; set => Set(ref _minOpeningDiagonalText, value); }
    public string WallEdgeMarginText { get => _wallEdgeMarginText; set => Set(ref _wallEdgeMarginText, value); }
    public string FloorEdgeMarginText { get => _floorEdgeMarginText; set => Set(ref _floorEdgeMarginText, value); }
    public string MaxExcessFactorText { get => _maxExcessFactorText; set => Set(ref _maxExcessFactorText, value); }
    public string MinHostThicknessText { get => _minHostThicknessText; set => Set(ref _minHostThicknessText, value); }
    public string DuplicatePercentText { get => _duplicatePercentText; set => Set(ref _duplicatePercentText, value); }
    public bool HasSettingsError
    {
        get => _hasSettingsError;
        private set
        {
            if (Set(ref _hasSettingsError, value))
            {
                _resetSettingsCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public string SettingsErrorText { get => _settingsErrorText; private set => Set(ref _settingsErrorText, value); }

    public string[] SymbolChoices { get => _symbolChoices; private set => Set(ref _symbolChoices, value); }
    public bool SymbolChoiceEnabled { get => _symbolChoiceEnabled; private set => Set(ref _symbolChoiceEnabled, value); }
    public string SymbolChoiceLabel { get => _symbolChoiceLabel; private set => Set(ref _symbolChoiceLabel, value); }
    public string SymbolChoiceToolTip { get => _symbolChoiceToolTip; private set => Set(ref _symbolChoiceToolTip, value); }

    public string? SelectedSymbol
    {
        get => _selectedSymbol;
        set
        {
            // The view sets the choice while the window refreshes; only a user's choice is saved.
            if (_updatingSettingsUi || value is null || !Set(ref _selectedSymbol, value) || _openingPreview is not { } preview)
            {
                return;
            }

            string stored = value == AutoSymbolLabel ? "" : value;
            _openingSettings = _openingSettings.WithPreferredSymbolName(preview.IsWall, stored);
            SaveAndRefreshOpeningPreview();
        }
    }

    /// <summary>True when the issue belongs in the list: not an inner row of a merged clash, and its status (or that of an unresolved hidden layer) and wall group are shown.</summary>
    public bool IsListed(ClashIssue issue) =>
        issue is { IsInner: false } && IsWallGroupSelected(issue.WallGroup)
        && (IsStatusSelected(issue.Status)
            || issue.Inner.Any(row => row.OwnStatus != ClashStatus.Resolved && IsStatusSelected(row.OwnStatus)));

    /// <summary>Keeps the grid's selection as the window knows it; blocked rows are removed from it.</summary>
    public void SetSelection(IReadOnlyList<ClashIssue> selected, ClashIssue? current)
    {
        if (_selectionBusy)
        {
            return;
        }

        _selected = selected.ToArray();
        _current = current;
        UpdateActions(showPreview: true);
    }

    /// <summary>Stops posted callbacks and drops a disk search still in progress, so its result is not raised once the window is closed.</summary>
    public void Close()
    {
        // The rows left unchecked will not be, so what was already refused is written now.
        WriteRefusals();
        _closed = true;
        _activity.DropLinkSearch();
        CancelAutoFixNow(_activity.AutoFix);
    }

    /// <summary>Stops the auto-fix run in flight and drops its in-window state, leaving the rest to the report write.</summary>
    private void CancelAutoFixNow(ClashAutoFixSession? session)
    {
        if (session is null)
        {
            return;
        }
        session.CancelRequested = true;
        _activity.EndAutoFix();
        IsAutoFixRunning = false;
        IsAutoFixCancelling = false;
    }

    /// <summary>
    /// Runs what waited for a free queue, then rewrites the progress line: a handler may end without reporting, so the
    /// queue is read again.
    /// </summary>
    public void UpdateProgress()
    {
        if (_activity.AutoFix is null && !_activity.IsWritingBatch && _activity.WaitingLinksSummary is { } summary
            && !_host.IsRequestQueued && _activity.LinkSearch is null)
        {
            RequestReportLinks(summary);
        }
        if (_activity.AutoFix is null && !_activity.IsWritingBatch && NeedsPreviewRetry && !_host.IsRequestQueued && _activity.LinkSearch is null)
        {
            NeedsPreviewRetry = false;
            UpdateActions();
        }
        RefreshProgress();
    }

    // The line names what the window waits for now; it is rewritten whenever that changes. An active line keeps the
    // window locked across consecutive steps, including requests that finish without a callback.
    private void RefreshProgress()
    {
        string? stage = _activity.StageCaption(Queue, _currentReport is not null);
        ProgressText = stage ?? "";
        ProgressActive = stage is not null;
    }

    // A closed window has no line to rewrite.
    private void ActivityChanged()
    {
        if (!_closed)
        {
            RefreshProgress();
        }
    }

    /// <summary>Reads the report files on a worker thread, then shows them on the UI thread.</summary>
    internal async Task ReadReportsAsync(IReadOnlyList<string> reportPaths)
    {
        var results = new (string Path, IReadOnlyList<ClashTest>? Tests)[reportPaths.Count];
        for (int index = 0; index < reportPaths.Count; index++)
        {
            if (_closed)
            {
                return;
            }
            string reportPath = reportPaths[index];
            // Parsing runs off the UI thread, so Revit answers and the progress bar moves while the report is read.
            string fileName = Path.GetFileName(reportPath);
            string caption = reportPaths.Count > 1
                ? $"Чтение {fileName} ({index + 1}/{reportPaths.Count})…"
                : $"Чтение {fileName}…";
            void ShowProgress()
            {
                if (_closed)
                {
                    return;
                }
                _activity.BeginReading(caption);
                UpdateProgress();
            }

            // The command starts on the UI thread. Block another import before yielding to the dispatcher.
            if (index == 0)
            {
                ShowProgress();
            }
            else
            {
                _host.Post(ShowProgress);
            }
            results[index] = (reportPath, null);
            try
            {
                results[index] = (reportPath, await Task.Run(() => ClashReportReader.Read(reportPath, _logger)).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                _logger.LogError(ex, "Could not import clash report {Path}", reportPath);
            }
        }

        // The import needs the Revit API, which belongs to Revit's main thread.
        if (!_closed)
        {
            _host.Post(() => ImportReports(results));
        }
    }

    /// <summary>Applies one result of a Revit handler: a status, missing links, a preview, a resolved clash or a regroup.</summary>
    internal void ApplyUpdate(ClashPaneUpdate update)
    {
        if (update.AutoFixStep is { } step)
        {
            if (_activity.AutoFix is { } session)
            {
                HandleAutoFixUpdate(session, step, update);
            }
            return;
        }
        if (update.StatusMessage is { } status)
        {
            // The next row's preview must not wipe the confirmation of the clash just resolved.
            if (_resolvedNotice is { } notice)
            {
                SetStatus($"{notice.Text} {status}", notice.Severity > update.Severity ? notice.Severity : update.Severity);
            }
            else
            {
                SetStatus(status, update.Severity);
            }
        }
        if (update.MissingLinks is { } missingLinks)
        {
            ApplyMissingLinks(missingLinks, update.ReplaceMissingLinks);
        }
        if (update.UpdateOpeningPreview || (_activity.SelectionPreview is not null && update.Severity == ClashMessageSeverity.Error))
        {
            ClashOpeningPanelState? result = update.OpeningPreview;
            if (_activity.SelectionPreview is { } pending && (pending.Settings != _openingSettings || !_host.IsReportDocumentEditable))
            {
                result = null;
            }
            else if (result is null && _activity.SelectionPreview is { } failed)
            {
                result = new ClashOpeningPanelState(failed.Issue, false, update.StatusMessage ?? "Не удалось проверить, можно ли исправить коллизию.",
                    ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, _openingSettings.LocalHostMode),
                    false, [], ClashMessageSeverity.Warning);
            }
            _activity.ForgetSelectionPreview();
            if (result is { } state && _selected.Any(issue => ReferenceEquals(issue, state.Issue)))
            {
                _selectionPreviews.RemoveAll(item => ReferenceEquals(item.Issue, state.Issue));
                _selectionPreviews.Add(state);
                if (state.Forbidden && _reportPath is { } reportPath)
                {
                    _refusals.RemoveAll(item => ReferenceEquals(item.Issue, state.Issue));
                    _refusals.Add((reportPath, state.Issue, state.SummaryText));
                }
            }
            else if (result is null)
            {
                _selectionPreviews.Clear();
            }
        }
        if (update.ResolveIssue is { } resolveIssue)
        {
            ResolveIssueCore(resolveIssue, update.StatusMessage);
        }
        // A newer report's deferred load takes precedence; UpdateProgress below runs it.
        if (update.DeferredLinksSummary is { } deferred)
        {
            _activity.WaitingLinksSummary ??= deferred;
        }
        if (update.RegroupList && _host.IsReportDocumentValid && _projectKey is { } projectKey)
        {
            _host.TryRaiseGrouping(_reportTests, projectKey);
        }
        UpdateActions();
        // The panel summary and the status line sit together under the snapshot: one copy is enough.
        if (update.StatusMessage is { Length: > 0 } shown && OpeningSummaryText.Contains(shown))
        {
            SetStatus(_resolvedNotice?.Text ?? "", _resolvedNotice?.Severity ?? ClashMessageSeverity.Info);
        }
        if (update.UpdateOpeningPreview)
        {
            _resolvedNotice = null;
        }
        UpdateProgress();
    }

    private void OpenReport()
    {
        if (_activity.ReadingReport is not null)
        {
            SetStatus("Дождитесь загрузки отчёта.", ClashMessageSeverity.Warning);
            return;
        }
        if (_currentReport is not null)
        {
            UnloadCurrentReport();
            return;
        }
        if (!_host.HasActiveDocument)
        {
            SetStatus("Сначала откройте модель Revit.", ClashMessageSeverity.Warning);
            return;
        }

        IReadOnlyList<string>? reportPaths = _host.PickReportFiles();
        if (reportPaths is not { Count: > 0 })
        {
            return;
        }

        _host.BeginImport();
        _ = ReadReportsAsync(reportPaths);
    }

    private void UnloadCurrentReport()
    {
        if (ReportBusy())
        {
            return;
        }

        if (_reports.Count == 1)
        {
            PreviewChanged?.Invoke(null);
            ClearReportState();
            SetStatus(IdleStatus);
        }
        else
        {
            int index = SelectedReportIndex;
            _reports.RemoveAt(index);
            UpdateReportChoices();
            (string summary, ClashMessageSeverity severity) = SelectReport(Math.Min(index, _reports.Count - 1));
            SetStatus(summary, severity);
        }
        UpdateProgress();
    }

    // Null tests mean that file's read failed; its reason is already in the log, so only the status is left to show.
    private void ImportReports(IReadOnlyList<(string Path, IReadOnlyList<ClashTest>? Tests)> results)
    {
        // The window may have closed while the reports were being read; the host it would talk to is disposed.
        if (_closed)
        {
            return;
        }

        _activity.EndReading();
        try
        {
            if (CommitReportsState(results, out string summary, out ClashMessageSeverity severity))
            {
                SetStatus(summary, severity);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not import clash reports");
            SetStatus(ImportFailedStatus, ClashMessageSeverity.Error);
        }
        finally
        {
            UpdateProgress();
        }
    }

    /// <summary>
    /// Guards, then commits the read reports into the window state, keeps the files with clashes of the open model and
    /// shows the first of them. <see langword="false"/> when nothing was imported; the status already explains why.
    /// </summary>
    private bool CommitReportsState(IReadOnlyList<(string Path, IReadOnlyList<ClashTest>? Tests)> results, out string summary, out ClashMessageSeverity severity)
    {
        summary = string.Empty;
        severity = ClashMessageSeverity.Info;
        if (results.Count == 0 || results.All(result => result.Tests is null))
        {
            SetStatus("Не удалось загрузить отчёт. Возможно, он ещё записывается: откройте его снова. Подробности в журнале.", ClashMessageSeverity.Error);
            return false;
        }
        if (results.All(result => result.Tests is { Count: 0 }))
        {
            SetStatus("Коллизии не найдены. Нужен HTML-отчёт с таблицей и ID элементов.", ClashMessageSeverity.Warning);
            return false;
        }
        // The UI stays free while the reports are being read, so the model may have been closed since.
        if (!_host.IsImportDocumentValid)
        {
            SetStatus("Модель закрыта. Откройте её и загрузите отчёт снова.", ClashMessageSeverity.Warning);
            return false;
        }
        // Another command may have taken the shared logger while the reports were being read.
        _host.OpenLog(ClashDocumentRole.Import);

        // Read the model identity before any field changes: it throws on a closed document.
        (string ModelName, string ModelPath, string? CentralPath) projectKey = _host.ImportProjectKey();
        _projectKey = projectKey;
        _openingPreview = null;

        var reports = new List<LoadedReport>();
        var dropped = new List<string>();
        var unreadable = new List<string>();
        foreach ((string reportPath, IReadOnlyList<ClashTest>? parsed) in results)
        {
            if (parsed is null)
            {
                unreadable.Add(Path.GetFileName(reportPath));
                continue;
            }
            IReadOnlyList<ClashTest> tests = ClashIssue.ResolveHostPaths(parsed, projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
            ClashIssue[] reportIssues = tests.SelectMany(test => test.Issues).ToArray();
            foreach (ClashIssue issue in reportIssues)
            {
                issue.LinkFile = issue.FindLinkFile(projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
            }

            // A report without a single clash of the open model is dropped: the 3D focus cannot reach any of its rows.
            ClashIssue[] projectIssues = reportIssues.Where(IsInProject).ToArray();
            string reportName = Path.GetFileName(reportPath);
            if (tests.Count == 0 || projectIssues.Length == 0)
            {
                dropped.Add(reportName);
                _logger.LogWarning("Clash report {Path} has no clashes for model {Model}", reportPath, projectKey.ModelName);
                continue;
            }
            reports.Add(new LoadedReport { Path = reportPath, Tests = tests, ReportIssues = reportIssues, ProjectIssues = projectIssues });
            _logger.LogInformation("Clash report {Path} loaded for model {Model}: tests={Tests}, clashes={Total}, inModel={InModel}",
                reportPath, projectKey.ModelName, tests.Count, reportIssues.Length, projectIssues.Length);
        }

        if (reports.Count == 0)
        {
            ClearReportState();
            _logger.LogWarning("None of {Count} clash reports has clashes for model {Model}", results.Count, projectKey.ModelName);
            ClashMessageSeverity emptySeverity = unreadable.Count > 0 ? ClashMessageSeverity.Error : ClashMessageSeverity.Warning;
            SetStatus(NoClashesSummary(projectKey.ModelName, dropped, unreadable), emptySeverity);
            return false;
        }

        _reports.Clear();
        _reports.AddRange(reports);
        UpdateReportChoices();
        _host.BindReport();
        (string fileSummary, ClashMessageSeverity fileSeverity) = SelectReport(0);

        summary = reports.Count == 1
            ? fileSummary
            : $"Отчётов: {reports.Count} · проверок: {reports.Sum(report => report.Tests.Count)}"
                + $" · коллизий: {reports.Sum(report => report.ProjectIssues.Length)} из {reports.Sum(report => report.ReportIssues.Length)}";
        summary += "\nДвойной клик или Enter покажет коллизию в 3D.";
        summary = AppendUnreadAndDropped(summary, unreadable, dropped, "Без коллизий модели");
        severity = unreadable.Count > 0 || fileSeverity == ClashMessageSeverity.Warning
            ? ClashMessageSeverity.Warning
            : ClashMessageSeverity.Info;
        return true;
    }

    private static string NoClashesSummary(string modelName, IReadOnlyList<string> dropped, IReadOnlyList<string> unreadable) =>
        AppendUnreadAndDropped(
            $"Нет коллизий модели {modelName}. Откройте нужную модель и загрузите отчёт снова.",
            unreadable, dropped, "Пропущены");

    private static string AppendUnreadAndDropped(string summary, IReadOnlyList<string> unreadable,
        IReadOnlyList<string> dropped, string droppedLabel)
    {
        if (unreadable.Count > 0)
        {
            summary += $"\nНе прочитаны: {string.Join(", ", unreadable)}.";
        }
        if (dropped.Count > 0)
        {
            summary += $"\n{droppedLabel}: {string.Join(", ", dropped)}.";
        }
        return summary;
    }

    /// <summary>Shows the report file at the index and queues what it still needs: the grouping and the link loading.</summary>
    private (string Summary, ClashMessageSeverity Severity) SelectReport(int index)
    {
        if (_currentReport is not null)
        {
            PreviewChanged?.Invoke(null);
        }

        LoadedReport report = _reports[index];
        _currentReport = report;
        _reportPath = report.Path;
        _reportTests = report.Tests;
        _projectIssues = report.ProjectIssues;
        _openingPreview = null;
        _activity.ForgetSelectionPreview();
        _selectionPreviews.Clear();
        _selected = [];
        _current = null;
        // Selecting a file re-syncs the links, so the previous answer no longer holds.
        report.LinksChecked = false;
        // Cached placement survives a file switch, but model marks may have changed.
        report.HasCurrentWallScan = false;
        UpdateLinkRows();
        string reportName = Path.GetFileName(report.Path);
        ShowReportIssues(report.ProjectIssues);
        RaiseChanged(nameof(SelectedReportIndex));
        UpdateWallGroupSummary();
        string summary = $"{reportName} · проверок: {report.Tests.Count}"
            + $" · коллизий: {report.ProjectIssues.Length} из {report.ReportIssues.Length}";
        if (_projectKey is not { } projectKey)
        {
            NotifyWallScan();
            return (summary, ClashMessageSeverity.Info);
        }

        ClashMessageSeverity severity = ClashMessageSeverity.Info;
        bool grouping = !HasListPlacement || !_host.IsReportDocumentActive;
        bool accepted = grouping
            ? _host.TryRaiseGrouping(report.Tests, projectKey)
            : _host.TryRaiseWallScan(new ClashWallScanScope(report.Tests, projectKey));
        if (!accepted)
        {
            summary += grouping
                ? "\nRevit занят. Выберите файл ещё раз."
                : "\nRevit занят. Марки не обновлены. Повторите попытку.";
            severity = ClashMessageSeverity.Warning;
        }

        NotifyWallScan();
        RequestReportLinks(summary);
        return (summary, severity);
    }

    // Loads (or locates on disk) the links the current report needs and the others of the section; waits for a pending request.
    private void RequestReportLinks(string summary)
    {
        _activity.WaitingLinksSummary = null;
        // The link handler works on the active document, which may have changed since the import.
        if (_closed || _currentReport is not { } report || _projectKey is not { } projectKey)
        {
            return;
        }
        // Kept until the report's model is active again.
        if (!_host.IsReportDocumentActive)
        {
            _activity.WaitingLinksSummary = summary;
            return;
        }
        if ((_host.IsRequestQueued && !_host.CanSupersedePending) || _activity.LinkSearch is not null)
        {
            _activity.WaitingLinksSummary = summary;
            return;
        }
        _host.ForgetUnresolvedLinks();
        ClashElement[][] linkElements = ClashIssue.FindLinkElements(report.ReportIssues,
            projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
        RaiseView(new ClashPaneLoadLinks(linkElements, report.Path, summary), summary, allowSupersedePreview: true);
    }

    // Back to the window's start: no report to show, so nothing of the previous import stays in the fields.
    private void ClearReportState()
    {
        _reports.Clear();
        _currentReport = null;
        _reportPath = null;
        _reportTests = [];
        _projectIssues = null;
        _projectKey = null;
        _openingPreview = null;
        _activity.ForgetSelectionPreview();
        _selectionPreviews.Clear();
        _selected = [];
        _current = null;
        UpdateReportChoices();
        UpdateLinkRows();
        ProjectIssuesChanged?.Invoke();
        UpdateWallGroupSummary();
        NotifyWallScan();
        UpdateIssueCount();
        UpdateActions();
    }

    // The choice list mirrors the loaded reports; the guard keeps the refresh's pushes away from the setter.
    private void UpdateReportChoices()
    {
        _updatingReportChoice = true;
        try
        {
            int previousCount = ReportFileChoices.Length;
            ReportFileChoices = _reports.Select(report => Path.GetFileName(report.Path)).ToArray();
            if ((previousCount == 0) != (_reports.Count == 0))
            {
                RaiseChanged(nameof(ReportButtonText));
            }
            // SelectReport publishes the new index once the replacement report is ready.
            if (_reports.Count == 0)
            {
                RaiseChanged(nameof(SelectedReportIndex));
            }
        }
        finally
        {
            _updatingReportChoice = false;
        }
    }

    internal bool TrySaveSettings(ClashWallGroupsViewModel wallGroups)
    {
        if (!TryCommitSettings())
        {
            return false;
        }

        // Automatic application may already have updated the in-memory values before a failed write.
        if (_settingsSaveFailed)
        {
            SaveOpeningSettings();
            if (_settingsSaveFailed)
            {
                SettingsErrorText = "Не удалось сохранить параметры. Проверьте доступ к ClashOpening.xml.";
                HasSettingsError = true;
                return false;
            }
        }

        if (wallGroups.HasUnsavedChanges)
        {
            wallGroups.SaveCommand.Execute(null);
        }
        return !wallGroups.HasUnsavedChanges;
    }

    /// <summary>For the closing limits window: a wrong value must not stay behind it and block the fix buttons.</summary>
    internal void CommitOrRestoreSettings()
    {
        if (!TryCommitSettings())
        {
            ApplySettingsToUi();
            HasSettingsError = false;
        }
    }

    internal void ApplyWallScan(ClashWallScanSnapshot? snapshot)
    {
        if (_closed)
        {
            return;
        }

        if (snapshot?.SourceTests is { } source && _projectKey is { } key
            && _reports.FirstOrDefault(item => ReferenceEquals(item.Tests, source)) is { } report)
        {
            report.WallScan = snapshot;
            report.HasCurrentWallScan = true;
            report.HasListPlacement |= snapshot.IncludesListPlacement;
            var counts = new Dictionary<ClashGroupKey, int>();
            foreach (ClashIssue issue in report.ProjectIssues)
            {
                var host = ClashWallScanSnapshot.FindHost(issue, key, snapshot.HostById);
                issue.ElementTypeName = ClashWallScanSnapshot.FindElementType(issue, key);
                issue.HostKind = host?.Kind ?? ClashHostKind.None;
                issue.WallCommentPrefix = host?.Prefix;
                issue.WallGroup = _wallGroupSettings.Classify(issue.GroupKey);
                var second = ClashWallScanSnapshot.FindHostPair(issue, key, snapshot.HostById);
                issue.SecondHostKind = second?.Kind ?? ClashHostKind.None;
                issue.SecondHostPrefix = second?.Prefix;
                issue.SecondHostGroup = _wallGroupSettings.Classify(issue.SecondGroupKey);
                if (!issue.IsInner && host is not null)
                {
                    ClashWallScanSnapshot.CountClash(counts, issue.GroupKey, second);
                }
            }
            report.ClashCounts = counts;
            if (ReferenceEquals(report, _currentReport))
            {
                UpdateWallGroupSummary();
                RefreshIssues();
            }
        }

        NotifyWallScan();
        UpdateProgress();
    }

    private void NotifyWallScan(bool? pending = null) =>
        WallScanUpdated?.Invoke(InitialWallScanForWindow, CountReportWallClashes(), pending ?? _host.IsWallScanPending);

    internal bool RequestWallScan()
    {
        if (_closed)
        {
            return false;
        }
        if (_activity.AutoFix is not null || _activity.IsWritingBatch)
        {
            SetStatus("Идёт автоисправление. Обновите марки после него.", ClashMessageSeverity.Warning);
            NotifyWallScan(false);
            return false;
        }

        if (!_host.HasActiveDocument)
        {
            SetStatus("Сначала откройте модель Revit.", ClashMessageSeverity.Warning);
            NotifyWallScan(false);
            return false;
        }

        if (!_host.IsReportDocumentActive || _projectKey is not { } key || _currentReport is not { } report)
        {
            NotifyWallScan(false);
            return false;
        }

        report.HasCurrentWallScan = false;
        bool accepted = _host.TryRaiseWallScan(new ClashWallScanScope(report.Tests, key));
        if (!accepted)
        {
            SetStatus("Revit занят. Марки не обновлены. Повторите попытку.", ClashMessageSeverity.Warning);
        }
        NotifyWallScan(accepted);
        UpdateProgress();
        return accepted;
    }

    internal bool ApplyWallGroupSettings(ClashWallGroupSettings updated)
    {
        if (_closed)
        {
            return false;
        }
        if (_activity.AutoFix is not null || _activity.IsWritingBatch)
        {
            SetStatus("Идёт автоисправление. Сохраните правила после него.", ClashMessageSeverity.Warning);
            return false;
        }

        try
        {
            _host.SaveWallGroupSettings(updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save ClashWallGroups settings");
            SetStatus("Не удалось сохранить правила. Проверьте доступ к ClashWallGroups.xml.", ClashMessageSeverity.Error);
            return false;
        }

        _wallGroupSettings = updated;

        foreach (ClashIssue issue in _reports.SelectMany(report => report.ProjectIssues))
        {
            issue.WallGroup = updated.Classify(issue.GroupKey);
            issue.SecondHostGroup = updated.Classify(issue.SecondGroupKey);
        }

        _logger.LogInformation(
            "Host group settings saved: wallCut={WallCut}, wallSkip={WallSkip}, wallEmpty={WallEmpty}, floorCut={FloorCut}, floorSkip={FloorSkip}, floorEmpty={FloorEmpty}, elementTypes={ElementTypes}",
            updated.CutPrefixes.Count, updated.SkipPrefixes.Count, updated.EmptyPrefixGroup,
            updated.FloorCutPrefixes.Count, updated.FloorSkipPrefixes.Count, updated.FloorEmptyPrefixGroup, updated.ElementTypeKeys.Count);
        UpdateWallGroupSummary();
        NotifyWallScan();
        RefreshIssues();
        SetStatus("Правила групп конструкций сохранены.");
        return true;
    }

    internal IReadOnlyDictionary<ClashGroupKey, int>? CountReportWallClashes() =>
        _host.IsReportDocumentActive ? _currentReport?.ClashCounts : null;

    private void UpdateWallGroupSummary()
    {
        if (_currentReport is { } report)
        {
            var (cut, skip, manual) = _wallGroupSettings.CountGroups(report.ClashCounts);
            HasWallClashes = cut + skip + manual > 0;
            HasUnassignedWallPrefixes = manual > 0;
            WallGroupsSummaryText = $"Авто: {cut} · Пропустить: {skip} · Вручную: {manual}";
            return;
        }

        HasWallClashes = false;
        HasUnassignedWallPrefixes = false;
        WallGroupsSummaryText = "Нет отчёта";
    }

    private void ShowReportIssues(ClashIssue[] projectIssues)
    {
        for (int index = 0; index < projectIssues.Length; index++)
        {
            projectIssues[index].ListOrder = index;
        }
        _projectIssues = projectIssues;
        if (HasListPlacement)
        {
            ClashListPlacement.AssignGroupLevels(projectIssues, IsListed);
        }
        ProjectIssuesChanged?.Invoke();
        UpdateIssueCount();
        UpdateActions();
    }

    private void RefreshIssues()
    {
        if (HasListPlacement && _projectIssues is not null)
        {
            ClashListPlacement.AssignGroupLevels(_projectIssues, IsListed);
        }
        IssuesRefreshRequested?.Invoke();
        UpdateIssueCount();
        UpdateActions();
    }

    private void UpdateIssueCount()
    {
        if (_projectIssues is null)
        {
            IssueCountText = "";
            return;
        }

        int total = 0;
        int open = 0;
        int listed = 0;
        foreach (ClashIssue issue in _projectIssues)
        {
            if (issue.IsInner)
            {
                continue;
            }

            total++;
            ClashStatus status = issue.Status;
            if (status != ClashStatus.Resolved)
            {
                open++;
            }
            if (IsListed(issue))
            {
                listed++;
            }
        }
        IssueCountText = $"Нерешённых: {open} из {total} · в списке: {listed}";
    }

    // Hides clashes whose elements all belong to other models: the 3D focus cannot reach them.
    private bool IsInProject(ClashIssue issue) =>
        _projectKey is var (name, path, central) && issue.TouchesProject(name, path, central);

    private bool IsStatusSelected(ClashStatus status) => status switch
    {
        ClashStatus.New => ShowNew,
        ClashStatus.Active => ShowActive,
        ClashStatus.Reviewed => ShowReviewed,
        ClashStatus.Approved => ShowApproved,
        ClashStatus.Resolved => ShowResolved,
        // Not a Navisworks status, so it has no filter: hiding the row would lose the clash.
        _ => true,
    };

    private bool IsWallGroupSelected(ClashWallGroup group) => group switch
    {
        ClashWallGroup.Cut => ShowWallCut,
        ClashWallGroup.Skip => ShowWallSkip,
        ClashWallGroup.Manual => ShowWallManual,
        _ => true,
    };

    private void ApplyMissingLinks(ClashElement[] missingLinks, bool replace)
    {
        if (_projectKey is not var (modelName, modelPath, centralPath))
        {
            return;
        }

        HashSet<string> missingKeys = ClashIssue.LinkKeys(missingLinks);
        foreach (LoadedReport report in _reports)
        {
            bool changed = false;
            foreach (ClashIssue issue in report.Tests.SelectMany(test => test.Issues))
            {
                bool isMissing = missingKeys.Count > 0 && issue.UsesAnyLink(missingKeys, modelName, modelPath, centralPath);
                if (replace || isMissing)
                {
                    changed |= issue.IsLinkMissing != isMissing;
                    issue.IsLinkMissing = isMissing;
                }
            }

            // Rows whose links came back must be grouped again; the selected file regroups on the handler's own request.
            if (changed && !ReferenceEquals(_currentReport, report))
            {
                report.HasListPlacement = false;
            }
        }
        if (_openingPreview is { Issue.IsLinkMissing: true })
        {
            _openingPreview = null;
        }
        // A replacing answer covers every link of the selected file.
        if (replace && _currentReport is { } current)
        {
            current.LinksChecked = true;
        }
        UpdateLinkRows();
    }

    private void UpdateLinkRows()
    {
        if (_currentReport is not { } report || _projectKey is not var (modelName, modelPath, centralPath))
        {
            LinkRows = [];
            return;
        }

        var rows = ClashIssue.FindLinkElements(report.ReportIssues, modelName, modelPath, centralPath)
            .Select(group =>
            {
                HashSet<string> keys = ClashIssue.LinkKeys(group);
                bool missing = report.ReportIssues.Any(issue => issue.IsLinkMissing && issue.TouchesProject(modelName, modelPath, centralPath)
                    && issue.UsesAnyLink(keys, modelName, modelPath, centralPath));
                return (Name: LinkFileRules.GetModelName(group[0].RevitPath ?? group[0].SourceModel!), Missing: missing);
            })
            // A report may name one model both by path and by name.
            .GroupBy(link => link.Name, StringComparer.OrdinalIgnoreCase)
            .Select(link => link.Any(item => item.Missing)
                ? new ClashLinkRow(link.Key, "не найдена", ClashMessageSeverity.Error)
                : report.LinksChecked
                    ? new ClashLinkRow(link.Key, "подключена", ClashMessageSeverity.Info)
                    : new ClashLinkRow(link.Key, "не проверена", ClashMessageSeverity.Warning));
        LinkRows = OrderLinkRows(rows).ToArray();
    }

    // Missing links first, then unchecked ones: the capped list must never hide a problem below the fold.
    private static IEnumerable<ClashLinkRow> OrderLinkRows(IEnumerable<ClashLinkRow> rows) => rows
        .OrderByDescending(row => row.Severity)
        .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase);

    private void UpdateActions(bool showPreview = false)
    {
        if (_selectionBusy)
        {
            return;
        }
        if (_refusals.Count > 0 && (NextUnchecked(_selected.Where(CanPreview)) is null || !_host.IsReportDocumentEditable
            || !_refusals.Exists(item => _selected.Contains(item.Issue))))
        {
            WriteRefusals();
        }

        ClashIssue[] blocked = _selected.Where(issue => issue.IsLinkMissing).ToArray();
        if (blocked.Length > 0)
        {
            // The grid drops the blocked rows from its selection; its selection events are ignored meanwhile.
            _selectionBusy = true;
            try
            {
                DeselectRequested?.Invoke(blocked);
            }
            finally
            {
                _selectionBusy = false;
            }
            _selected = _selected.Where(issue => !issue.IsLinkMissing).ToArray();
            if (_current is { IsLinkMissing: true })
            {
                _current = null;
            }
            showPreview = true;
        }

        ClashIssue[] selected = _selected;
        ClashIssue? singleIssue = selected.Length == 1 ? selected[0] : null;
        if (showPreview)
        {
            PreviewChanged?.Invoke(singleIssue?.ImagePath);
        }

        bool editableDocument = _host.IsReportDocumentEditable;
        bool zoneZoomed = IsAnyZoneZoomed(selected);
        IsolateClashEnabled = zoneZoomed;
        IsolateToolTip = zoneZoomed ? IsolateToolTipText : $"{IsolateToolTipText} {ZoneZoomToolTip}";
        _resolveEnabled = _reportPath is not null && singleIssue is { IsLinkMissing: false } && _host.CanResolve(singleIssue) && !_activity.IsWritingStatus && _activity.AutoFix is null;
        _activeEnabled = _reportPath is not null && !_activity.IsWritingStatus && _activity.AutoFix is null
            && CanChangeActivity(selected, zoneZoomed);
        _autoFixEnabled = _currentReport is not null && editableDocument && !_activity.IsWritingStatus && _activity.AutoFix is null && _activity.LinkSearch is null && _activity.ReadingReport is null;
        bool allActive = AllActive(selected);
        IsSelectedActive = allActive;
        ActiveButtonText = allActive ? UnmarkActiveText : MarkActiveText;
        UpdateOpeningPanel(singleIssue, editableDocument, zoneZoomed);
        _activeCommand.RaiseCanExecuteChanged();
        _resolveCommand.RaiseCanExecuteChanged();
        _openingCommand.RaiseCanExecuteChanged();
        _autoFixCommand.RaiseCanExecuteChanged();
        _cancelAutoFixCommand.RaiseCanExecuteChanged();
    }

    private void UpdateOpeningPanel(ClashIssue? singleIssue, bool editableDocument, bool zoneShown)
    {
        ClashIssue[] selected = _selected;
        _selectionPreviews.RemoveAll(state => !selected.Any(issue => ReferenceEquals(issue, state.Issue)));
        _openingPreview = _selectionPreviews.FirstOrDefault(state => ReferenceEquals(state.Issue, singleIssue));
        RefreshLocalHostMode();
        string defaultButtonText = _wallFixPreview is { } wallFix && !LocalHostModeEnabled
            ? wallFix.ButtonLabel
            : ClashOpeningPresentation.FormatButtonLabel(ClashOpeningActionKind.Create, _openingSettings.LocalHostMode);
        OpeningToolTip = zoneShown ? DefaultOpeningToolTip : ZoneZoomToolTip;
        OpeningSummarySeverity = ClashMessageSeverity.Info;

        ClashIssue? held = selected.FirstOrDefault(issue => issue.BlocksPlacement);
        ClashOpeningPanelState? refused = selected.Length > 1 ? _selectionPreviews.FirstOrDefault(state => state.Forbidden) : null;
        if (held is not null || refused is not null)
        {
            OpeningSummaryText = held is null ? $"{refused!.Issue.Name} · {refused.SummaryText}"
                : selected.Length > 1 ? $"{held.Name} · {BlockedText}" : BlockedText;
            OpeningSummarySeverity = held is null ? refused!.Severity : ClashMessageSeverity.Warning;
            OpeningSummaryVisible = true;
            OpeningButtonText = defaultButtonText;
            _openingEnabled = false;
            RefreshSymbolChoices(null);
            // The other selected rows still get their check, so every forbidden one is marked.
            if (selected.Length > 1 && editableDocument && NextUnchecked(selected.Where(CanPreview)) is { } other)
            {
                RequestSelectionPreview(other);
            }
            return;
        }

        if (selected.Length > 1)
        {
            OpeningSummaryText = $"Выбрано: {selected.Length} · общее задание/отверстие для одной конструкции";
            OpeningSummaryVisible = true;
            OpeningButtonText = _openingSettings.LocalHostMode == ClashOpeningMode.Task
                ? $"Общее задание ({selected.Length})"
                : $"Общее задание / отверстие ({selected.Length})";
            _openingEnabled = false;
            if (_selectionPreviews.FirstOrDefault(state => state.Kind == ClashPreviewKind.WallFix) is { } pair)
            {
                OpeningSummaryText = $"{pair.Issue.Name} · Стену с конструкцией исправляйте по одной коллизии.";
                OpeningSummarySeverity = ClashMessageSeverity.Warning;
            }
            else if (_selectionPreviews.FirstOrDefault(state => !state.CanExecute && state.Kind != ClashPreviewKind.ResolveOnly) is { } blocked)
            {
                OpeningSummaryText = $"{blocked.Issue.Name} · {blocked.SummaryText}";
                OpeningSummarySeverity = blocked.Severity;
            }
            else if (editableDocument && _activity.AutoFix is null && !_activity.IsWritingBatch && selected.All(CanPreview))
            {
                ClashIssue? next = NextUnchecked(selected);
                _openingEnabled = next is null && zoneShown && !_activity.IsWritingStatus;
                if (next is not null)
                {
                    RequestSelectionPreview(next);
                }
            }
            RefreshSymbolChoices(null);
            return;
        }

        if (singleIssue is not null && _openingPreview is { } preview && ReferenceEquals(preview.Issue, singleIssue))
        {
            OpeningSummarySeverity = preview.Severity;
            OpeningSummaryText = preview.SummaryText;
            OpeningSummaryVisible = true;
            OpeningButtonText = preview.ButtonLabel;
            // An existing task or opening needs nothing but the report entry, so its button waits until the clash can be marked resolved.
            bool canExecute = preview.Kind == ClashPreviewKind.ResolveOnly ? _host.CanResolve(singleIssue) : preview.CanExecute;
            _openingEnabled = editableDocument && canExecute && zoneShown
                && !singleIssue.IsLinkMissing && singleIssue.Status != ClashStatus.Resolved && !_activity.IsWritingStatus && _activity.AutoFix is null;
            if (zoneShown && preview.Kind == ClashPreviewKind.ResolveOnly)
            {
                // The caption is the same as right after a placement, where the button is off: the tooltip tells this press resolves.
                OpeningToolTip = ResolvedInPlaceToolTip;
            }
            RefreshSymbolChoices(preview);
            return;
        }

        OpeningSummaryVisible = false;
        OpeningSummaryText = "";
        OpeningButtonText = defaultButtonText;
        _openingEnabled = false;
        if (editableDocument && _activity.AutoFix is null && !_activity.IsWritingBatch && singleIssue is not null && CanPreview(singleIssue))
        {
            RequestSelectionPreview(singleIssue);
        }
        RefreshSymbolChoices(null);
    }

    private ClashIssue? NextUnchecked(IEnumerable<ClashIssue> issues) =>
        issues.FirstOrDefault(issue => !_selectionPreviews.Any(state => ReferenceEquals(state.Issue, issue)));

    // One clash is zoomed at a time, so a shared opening or status needs the zone of any one selected row.
    private bool IsAnyZoneZoomed(ClashIssue[] selected) => selected.Any(_host.WasZoneZoomed);

    // A shared action needs one zoomed row. Reopening a resolved row requires its own zone zoom.
    private bool CanChangeActivity(ClashIssue[] selected, bool zoneZoomed) =>
        zoneZoomed && selected.All(issue => issue.HasStatusCell && !issue.HasReviewDecision
            && (issue.Status != ClashStatus.Resolved || _host.WasZoneZoomed(issue)));

    private static bool CanPreview(ClashIssue issue) =>
        issue is { FirstElement: not null, SecondElement: not null, IsLinkMissing: false }
        && issue.Status != ClashStatus.Resolved && !issue.BlocksPlacement;

    // Built on first use for the current report; a new _reportTests list rebuilds it.
    private ClashTest? FindTest(ClashIssue issue)
    {
        if (!ReferenceEquals(_indexedTests, _reportTests))
        {
            _testByIssue.Clear();
            foreach (ClashTest test in _reportTests)
            {
                foreach (ClashIssue row in test.Issues)
                {
                    _testByIssue[row] = test;
                }
            }
            _indexedTests = _reportTests;
        }

        return _testByIssue.TryGetValue(issue, out ClashTest? found) ? found : null;
    }

    // By reference: the record's value equality covers mutable fields and must not decide which test a row belongs to.
    private sealed class SameRow : IEqualityComparer<ClashIssue>
    {
        public bool Equals(ClashIssue? x, ClashIssue? y) => ReferenceEquals(x, y);

        public int GetHashCode(ClashIssue issue) => RuntimeHelpers.GetHashCode(issue);
    }

    private static bool AllActive(ClashIssue[] issues) =>
        issues.Length > 0 && issues.All(issue => issue.Status == ClashStatus.Active);

    private void ToggleActive()
    {
        ClashIssue[] selected = _selected;
        if (_reportPath is not { } reportPath || !_activeEnabled || ReportBusy(ClashWaitTolerance.SupersedePreview))
        {
            return;
        }
        // The zone zoom may have been forgotten since the button was enabled.
        bool zoneZoomed = IsAnyZoneZoomed(selected);
        if (!CanChangeActivity(selected, zoneZoomed))
        {
            UpdateActions();
            return;
        }

        ClashStatus status = AllActive(selected) ? ClashStatus.New : ClashStatus.Active;
        // Unmarking touches only active rows. Marking leaves resolved rows resolved, unless the whole clash is reopened.
        // The outer row follows the same rule by its own status: its Status is borrowed from the layers under it.
        IEnumerable<ClashIssue> changed = selected.SelectMany(issue => issue.WithInner()
            .Where(row => status == ClashStatus.New
                ? row.OwnStatus == ClashStatus.Active
                : issue.Status == ClashStatus.Resolved || row.OwnStatus != ClashStatus.Resolved));
        (ClashTest Test, ClashIssue Row)[] rows = WithTests(changed);
        _host.OpenLog(ClashDocumentRole.Report);
        _activity.BeginStatusWrite(ClashStatusWriteKind.Button);
        UpdateActions();
        var write = new ClashStatusWrite(status, rows);
        _resolution = _statusWriter.SaveAsync(reportPath, [write], outcomes => CompleteStatusMark(outcomes[0], reportPath, null));
    }

    // A forbidden opening is left to the designer: the clash goes to «Активн.» without a press.
    private void WriteRefusals()
    {
        // A button's write or an auto fix goes first; the refusals wait for it.
        if (_refusals.Count == 0 || _activity.IsWritingStatus || _activity.AutoFix is not null)
        {
            return;
        }

        string reportPath = _refusals[0].ReportPath;
        var batch = _refusals.FindAll(item => item.ReportPath == reportPath);
        _refusals.RemoveAll(item => item.ReportPath == reportPath);
        (ClashTest Test, ClashIssue Row)[] rows = ForbiddenRows(batch.Select(item => item.Issue));
        if (rows.Length == 0)
        {
            return;
        }
        _host.OpenLog(ClashDocumentRole.Report);
        _activity.BeginStatusWrite(ClashStatusWriteKind.AutoMark);
        string reason = string.Join(" ", batch.Select(item => item.Reason).Distinct());
        var write = new ClashStatusWrite(ClashStatus.Active, rows);
        _resolution = _statusWriter.SaveAsync(reportPath, [write], outcomes => CompleteStatusMark(outcomes[0], reportPath, reason));
    }

    // Review decisions and resolved rows stay as they are.
    private (ClashTest Test, ClashIssue Row)[] ForbiddenRows(IEnumerable<ClashIssue> issues)
    {
        IEnumerable<ClashIssue> forbidden = issues
            .Where(issue => !issue.BlocksPlacement && issue.Status != ClashStatus.Resolved)
            .SelectMany(issue => issue.WithInner())
            .Where(row => row.HasStatusCell && row.OwnStatus != ClashStatus.Resolved);
        return WithTests(forbidden);
    }

    // Rows with the test each is written under; a row of no test is left out.
    private (ClashTest Test, ClashIssue Row)[] WithTests(IEnumerable<ClashIssue> rows)
    {
        var writes = new List<(ClashTest Test, ClashIssue Row)>();
        foreach (ClashIssue row in rows)
        {
            if (FindTest(row) is { } test)
            {
                writes.Add((test, row));
            }
        }
        return [.. writes];
    }

    // The report, or a later mark over it, does not say «Исправлено» yet.
    private static bool NeedsResolvedWrite(ClashIssue row) =>
        !row.MarkedResolved && (row.MarkedStatus is not null || row.ReportStatus != ClashStatus.Resolved);

    // The rows follow the report, or the status line says why they keep what the window knows.
    private void CompleteStatusMark(ClashStatusWrite write, string reportPath, string? reason)
    {
        _activity.EndStatusWrite();
        if (_closed)
        {
            return;
        }

        if (write.Failure is { } failure)
        {
            ShowSaveFailure(failure);
        }
        else
        {
            foreach ((_, ClashIssue row) in write.Rows)
            {
                row.MarkedStatus = write.Status;
            }
            string names = string.Join(", ", write.Rows.Select(item => item.Row.Name));
            _logger.LogInformation("Clash {Clash} marked {Status} in {Path}", names, write.Status, reportPath);
            string marked = $"{names}: {(write.Status == ClashStatus.Active ? "статус «Активн.»." : "статус «Новый».")}";
            SetStatus(reason is null ? marked : $"{marked} {reason}", reason is null ? ClashMessageSeverity.Info : ClashMessageSeverity.Warning);
        }
        RefreshIssues();
        UpdateActions();
    }

    // One line for both outcomes: the report is not as it was read, or it cannot be written.
    private void ShowSaveFailure(ClashStatusWriteFailure failure)
    {
        (string message, ClashMessageSeverity severity) = failure == ClashStatusWriteFailure.ReportChanged
            ? ("Отчёт изменился. Загрузите его снова.", ClashMessageSeverity.Warning)
            : ("Не удалось сохранить статус. Проверьте доступ к файлу.", ClashMessageSeverity.Error);
        SetStatus(message, severity);
    }

    private void RequestSelectionPreview(ClashIssue issue)
    {
        if (_closed || _reportPath is null || _activity.AutoFix is not null || _activity.IsWritingStatus)
        {
            return;
        }
        if (_activity.LinkSearch is not null || _host.IsRequestQueued)
        {
            NeedsPreviewRetry = true;
            return;
        }
        NeedsPreviewRetry = false;
        // ApplyUpdate can run inside the same ExternalEvent that will check the next row.
        ClashIssue[] selection = _selected;
        _host.Post(() =>
        {
            if (_closed || _activity.AutoFix is not null || _activity.IsWritingStatus || !ReferenceEquals(selection, _selected) || !_host.IsReportDocumentEditable
                || _selectionPreviews.Any(state => ReferenceEquals(state.Issue, issue)))
            {
                return;
            }
            var request = new ClashPanePreview(issue, _openingSettings);
            if (_activity.LinkSearch is not null || _host.IsRequestQueued || !_host.TryRaise(request, allowSupersedePreview: false))
            {
                NeedsPreviewRetry = true;
                return;
            }
            _activity.AwaitSelectionPreview(request);
            NeedsPreviewRetry = false;
        });
    }

    private void RefreshSymbolChoices(ClashOpeningPanelState? preview)
    {
        _updatingSettingsUi = true;
        try
        {
            if (preview is null || preview.AvailableSymbols.Length == 0)
            {
                SymbolChoices = [AutoSymbolLabel];
                SetSelectedSymbol(AutoSymbolLabel);
                SymbolChoiceEnabled = false;
                SymbolChoiceLabel = DefaultSymbolLabel;
                SymbolChoiceToolTip = DefaultSymbolToolTip;
                return;
            }

            SymbolChoices = [AutoSymbolLabel, .. preview.AvailableSymbols];
            SymbolChoiceEnabled = true;
            SymbolChoiceLabel = preview.IsWall ? "Тип семейства (стена)" : "Тип семейства (перекрытие)";
            SymbolChoiceToolTip = ActiveSymbolToolTip;
            string preferred = _openingSettings.GetPreferredSymbolName(preview.IsWall);
            string? matched = string.IsNullOrWhiteSpace(preferred)
                ? null
                : preview.AvailableSymbols.FirstOrDefault(name => string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase));
            SetSelectedSymbol(matched ?? AutoSymbolLabel);
        }
        finally
        {
            _updatingSettingsUi = false;
        }
    }

    private void SetSelectedSymbol(string value) => Set(ref _selectedSymbol, value, nameof(SelectedSymbol));

    private void ApplySettingsToUi()
    {
        _updatingSettingsUi = true;
        try
        {
            PipeClearanceText = FormatMm(_openingSettings.PipeClearanceMm);
            DuctClearanceText = FormatMm(_openingSettings.DuctClearanceMm);
            TrayClearanceText = FormatMm(_openingSettings.TrayClearanceMm);
            SizeStepText = FormatMm(_openingSettings.SizeStepMm);
            ElevationStepText = FormatMm(_openingSettings.ElevationStepMm);
            MergeGapText = FormatMm(_openingSettings.MergeGapMm);
            MaxTrimText = FormatMm(_openingSettings.MaxTrimMm);
            MaxOpeningDiagonalText = FormatMm(_openingSettings.MaxOpeningDiagonalMm);
            MinOpeningDiagonalText = FormatMm(_openingSettings.MinOpeningDiagonalMm);
            WallEdgeMarginText = FormatMm(_openingSettings.WallEdgeMarginMm);
            FloorEdgeMarginText = FormatMm(_openingSettings.FloorEdgeMarginMm);
            MaxExcessFactorText = _openingSettings.MaxExcessFactor.ToString("0.###", CultureInfo.CurrentCulture);
            MinHostThicknessText = FormatMm(_openingSettings.MinHostThicknessMm);
            DuplicatePercentText = FormatMm(_openingSettings.DuplicatePercent);
            AutoFixMarkResolved = _openingSettings.AutoFixMarkResolved;
        }
        finally
        {
            _updatingSettingsUi = false;
        }
        RefreshLocalHostMode();
    }

    private void RefreshLocalHostMode()
    {
        if (_openingPreview is { } preview)
        {
            _wallFixPreview = preview.Kind == ClashPreviewKind.WallFix ? preview : null;
        }
        bool wallFix = _wallFixPreview is { } shown && _selected.Length == 1 && ReferenceEquals(_selected[0], shown.Issue);
        int modeIndex = _openingSettings.LocalHostMode == ClashOpeningMode.Task ? 1 : 0;
        // Written past the setter, which saves the user's choice.
        Set(ref _localHostModeIndex, wallFix ? 2 : modeIndex, nameof(LocalHostModeIndex));
        LocalHostModeEnabled = !wallFix;
    }

    private bool TryCommitSettings()
    {
        if (_updatingSettingsUi)
        {
            return true;
        }

        if (!TryReadLength(PipeClearanceText, out double pipe)
            || !TryReadLength(DuctClearanceText, out double duct)
            || !TryReadLength(TrayClearanceText, out double tray)
            || !TryReadLength(SizeStepText, out double sizeStep)
            || !TryReadLength(ElevationStepText, out double elevationStep)
            || !TryReadLength(MergeGapText, out double mergeGap)
            || !TryReadLength(MaxTrimText, out double maxTrim)
            || !TryReadLength(MaxOpeningDiagonalText, out double maxOpening)
            || !TryReadLength(MinOpeningDiagonalText, out double minOpening)
            || !TryReadLength(WallEdgeMarginText, out double wallMargin)
            || !TryReadLength(FloorEdgeMarginText, out double floorMargin)
            || !TryReadFactor(MaxExcessFactorText, out double maxExcessFactor)
            || !TryReadLength(MinHostThicknessText, out double minHost)
            || !TryReadLength(DuplicatePercentText, out double duplicate)
            || duplicate is < 50 or > 100
            || sizeStep < 1
            || minOpening > maxOpening)
        {
            SettingsErrorText = SettingsRangeMessage;
            HasSettingsError = true;
            return false;
        }

        HasSettingsError = false;
        ClashOpeningSettings updated = (_openingSettings with
        {
            PipeClearanceMm = pipe,
            DuctClearanceMm = duct,
            TrayClearanceMm = tray,
            SizeStepMm = sizeStep,
            ElevationStepMm = elevationStep,
            MergeGapMm = mergeGap,
            MaxTrimMm = maxTrim,
            MaxOpeningDiagonalMm = maxOpening,
            MinOpeningDiagonalMm = minOpening,
            WallEdgeMarginMm = wallMargin,
            FloorEdgeMarginMm = floorMargin,
            MaxExcessFactor = maxExcessFactor,
            MinHostThicknessMm = minHost,
            DuplicatePercent = duplicate,
            AutoFixMarkResolved = _autoFixMarkResolved,
        }).Sanitize();

        if (updated == _openingSettings)
        {
            return true;
        }

        _openingSettings = updated;
        SaveAndRefreshOpeningPreview();
        return true;
    }

    private void SaveOpeningSettings()
    {
        try
        {
            _host.SaveSettings(_openingSettings);
            _settingsSaveFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _settingsSaveFailed = true;
            _logger.LogWarning(ex, "Could not save ClashOpening settings");
        }
    }

    private void SaveAndRefreshOpeningPreview()
    {
        SaveOpeningSettings();
        _resetSettingsCommand.RaiseCanExecuteChanged();
        _selectionPreviews.Clear();
        UpdateActions();
    }

    private void ResetSettings()
    {
        bool changed = _openingSettings != _defaultOpeningSettings;
        HasSettingsError = false;
        _openingSettings = _defaultOpeningSettings;
        ApplySettingsToUi();
        if (changed)
        {
            SaveAndRefreshOpeningPreview();
        }
    }

    private static bool TryReadLength(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value)
        && value is >= 0 and <= 10_000;

    // A factor is typed with a fraction: a comma and a dot both mean the decimal separator.
    private static bool TryReadFactor(string text, out double value) =>
        double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && value is >= 0 and <= 10_000;

    private static string FormatMm(double value) =>
        Math.Round(value, 1).ToString("0.#", CultureInfo.CurrentCulture);

    private void FocusIssue()
    {
        if (_reportPath is null || _current is not { IsLinkMissing: false } issue || ReportBusy(ClashWaitTolerance.SupersedePreview | ClashWaitTolerance.DuringAutoMark))
        {
            return;
        }

        var request = new ClashPaneFocus(issue, _reportPath, _openingSettings)
        {
            ResolvedNeighbourIds = issue.ResolvedNeighbourIds(ProjectIssues, IsLinked),
        };
        RaiseView(request, "Revit занят. Повторите попытку.", allowSupersedePreview: true, busySeverity: ClashMessageSeverity.Warning);
    }

    // Without a project key nothing is known to be linked, so no neighbours are painted.
    private bool IsLinked(ClashElement item) =>
        _projectKey is { } key && !item.MatchesProject(key.ModelName, key.ModelPath, key.CentralPath);

    private void ExecuteOpening()
    {
        ClashIssue[] selected = _selected;
        if (_reportPath is null || selected.Length == 0 || !_openingEnabled || selected.Any(item => item.IsLinkMissing))
        {
            return;
        }
        if (!TryCommitSettings() || !_openingEnabled)
        {
            return;
        }
        // The button can be stale: the zone zoom may have been forgotten since it was lit.
        if (!IsAnyZoneZoomed(selected))
        {
            UpdateActions();
            return;
        }
        if (ReportBusy(ClashWaitTolerance.SupersedePreview))
        {
            return;
        }

        // The press means what the button showed: only the report entry while the task or opening is in place.
        bool resolveOnly = selected.Length == 1
            && _openingPreview is { Kind: ClashPreviewKind.ResolveOnly } preview && ReferenceEquals(preview.Issue, selected[0]);
        RaiseView(new ClashPaneExecute(selected, _openingSettings) { ResolveOnly = resolveOnly },
            "Revit занят. Повторите попытку.", allowSupersedePreview: true, busySeverity: ClashMessageSeverity.Warning);
    }

    private void ResolveIssue()
    {
        if (_selected.Length != 1 || _selected[0] is not { IsLinkMissing: false } issue
            || !_host.CanResolve(issue) || ReportBusy(ClashWaitTolerance.SupersedePreview))
        {
            return;
        }

        RaiseView(new ClashPaneResolve(issue), "Revit занят. Повторите попытку.", allowSupersedePreview: true);
    }

    private void ResolveIssueCore(ClashIssue issue, string? prefixMessage)
    {
        if (_reportPath is not { } reportPath || !_host.IsReportDocumentActive || !_host.CanResolve(issue))
        {
            return;
        }

        ClashTest? test = FindTest(issue);
        if (test is null)
        {
            return;
        }

        // A failed write into the report goes to the module's own log, even if another command took the shared logger since.
        _host.OpenLog(ClashDocumentRole.Report);
        _activity.BeginStatusWrite(ClashStatusWriteKind.Button);
        // Hidden rows of a merged clash are written together with it: all of them or none.
        ClashIssue[] rows = issue.Inner
            .Where(NeedsResolvedWrite)
            .Concat(new[] { issue })
            .ToArray();
        var write = new ClashStatusWrite(ClashStatus.Resolved, rows.Select(row => (test, row)).ToArray());
        _resolution = _statusWriter.SaveAsync(reportPath, [write], outcomes => CompleteResolution(outcomes[0], issue, reportPath, prefixMessage));
    }

    private void CompleteResolution(ClashStatusWrite write, ClashIssue issue, string reportPath, string? prefixMessage)
    {
        _activity.EndStatusWrite();
        if (_closed)
        {
            return;
        }

        if (write.Failure is { } failure)
        {
            ShowSaveFailure(failure);
            UpdateActions();
            return;
        }

        // Let the review session schedule highlight removal before changing the merged clash's status.
        // The report is already saved, so reflect its status even if the zoom was invalidated during the write.
        _ = _host.TryResolve(issue, () => true);
        foreach ((_, ClashIssue row) in write.Rows)
        {
            row.MarkedResolved = true;
        }

        string names = string.Join(", ", new[] { issue }.Concat(issue.Inner).Select(row => row.Name));
        _logger.LogInformation("Clash {Clash} marked resolved in {Path}", names, reportPath);
        string resolvedText = $"{names}: статус «Исправлено».";
        _resolvedNotice = (string.IsNullOrWhiteSpace(prefixMessage) ? resolvedText : $"{prefixMessage} {resolvedText}", ClashMessageSeverity.Info);
        SetStatus(_resolvedNotice.Value.Text);
        _openingPreview = null;
        _selectionPreviews.Clear();
        // A queued preview of the next row carries the clear with it; on the last row nothing else would.
        _host.Post(() =>
        {
            if (!_closed && _activity.AutoFix is null && !_activity.IsWritingBatch && _host.HasPendingClear)
            {
                RaiseView(new ClashPaneClearHighlight(), "Статус «Исправлено» записан.");
            }
        });

        // The next clash is picked from the grid's order, before the refresh changes it.
        // Past the last row the search starts over from the top; the resolved clash itself never matches.
        ClashIssue[] visible = VisibleIssueSource?.Invoke().ToArray() ?? [];
        ClashIssue? nextIssue = visible
            .SkipWhile(candidate => !ReferenceEquals(candidate, issue))
            .Skip(1)
            .Concat(visible)
            .FirstOrDefault(candidate => candidate.Status != ClashStatus.Resolved && !candidate.IsLinkMissing);

        RefreshIssues();
        if (nextIssue is not null)
        {
            SelectIssueRequested?.Invoke(nextIssue);
        }
        UpdateActions();
    }

    private void OnActiveDocumentChanged()
    {
        if (!_host.IsReportDocumentEditable)
        {
            _selectionPreviews.Clear();
            if (_activity.AutoFix is { } session)
            {
                session.StoppedByDocumentChange = true;
                session.CancelRequested = true;
                IsAutoFixCancelling = true;
                UpdateProgress();
            }
        }
        NotifyWallScan();
        UpdateProgress();
        UpdateActions();
    }

    // The reopened model may differ from the one that was closed: selecting the report again re-reads marks and links.
    private void OnReportDocumentReopened()
    {
        if (_closed || _currentReport is null)
        {
            return;
        }
        (string summary, ClashMessageSeverity severity) = SelectReport(SelectedReportIndex);
        SetStatus(summary, severity);
        UpdateProgress();
    }

    private void StartAutoFix()
    {
        if (_currentReport is not { } report || _reportPath is not { } reportPath || _projectIssues is not { } projectIssues)
        {
            return;
        }
        if (!IsReadyForAutoFix() || !TryCommitSettings())
        {
            return;
        }
        if (_host.IsGroupingPending || _host.IsWallScanPending)
        {
            SetStatus("Дождитесь обновления марок.", ClashMessageSeverity.Warning);
            return;
        }
        if (!HasListPlacement)
        {
            SetStatus("Дождитесь завершения группировки коллизий.", ClashMessageSeverity.Warning);
            return;
        }

        if (!report.HasCurrentWallScan)
        {
            SetStatus("Сначала обновите марки конструкций.", ClashMessageSeverity.Warning);
            return;
        }

        ClashOpeningSettings openingSettings = _openingSettings;
        var rules = _wallGroupSettings;
        var scan = LastWallScan;
        ClashAutoFixPlan plan = ClashAutoFix.BuildPlan(projectIssues, _projectKey, openingSettings);
        if (plan.Candidates.Count == 0)
        {
            SetStatus(plan.FormatEmptyMessage(), ClashMessageSeverity.Warning);
            return;
        }
        if (!_host.ConfirmAutoFix(plan))
        {
            return;
        }
        // ConfirmAutoFix runs a modal message loop; re-check everything before mutating the model.
        if (_closed || !ReferenceEquals(_reportPath, reportPath) || !ReferenceEquals(_projectIssues, projectIssues))
        {
            return;
        }
        if (!IsReadyForAutoFix())
        {
            return;
        }
        if (_openingSettings != openingSettings)
        {
            SetStatus("Настройки изменились. Запустите автоисправление заново.", ClashMessageSeverity.Warning);
            return;
        }

        if (_host.IsGroupingPending || _host.IsWallScanPending || !HasListPlacement || !report.HasCurrentWallScan ||
            !ReferenceEquals(rules, _wallGroupSettings) || !ReferenceEquals(scan, LastWallScan))
        {
            SetStatus("Группы обновляются или изменились. Запустите автоисправление заново.", ClashMessageSeverity.Warning);
            return;
        }

        _host.OpenLog(ClashDocumentRole.Report);
        _logger.LogInformation(
            "Auto-fix started: report={Report}, candidates={Count}, mode={Mode}, markResolved={MarkResolved}",
            reportPath, plan.Candidates.Count, plan.LocalHostMode, plan.MarkResolved);

        _openingPreview = null;
        _selectionPreviews.Clear();
        _activity.ForgetSelectionPreview();
        NeedsPreviewRetry = false;
        _resolvedNotice = null;
        _activity.BeginAutoFix(new ClashAutoFixSession(plan.Candidates, reportPath, openingSettings, rules));
        ProgressMaximum = plan.Candidates.Count;
        ProgressValue = 0;
        IsAutoFixCancelling = false;
        IsAutoFixRunning = true;
        UpdateActions();
        RaiseNextAutoFixStep();
    }

    // Checked before the confirmation and again after it; the status line says what is in the way.
    private bool IsReadyForAutoFix()
    {
        if (!_host.IsReportDocumentEditable)
        {
            SetStatus("Откройте модель отчёта с правом редактирования.", ClashMessageSeverity.Warning);
            return false;
        }
        if (ReportBusy(ClashWaitTolerance.SupersedePreview))
        {
            return false;
        }
        if (_activity.WaitingLinksSummary is not null)
        {
            SetStatus("Дождитесь обновления связей отчёта.", ClashMessageSeverity.Warning);
            return false;
        }
        return true;
    }

    private void RaiseNextAutoFixStep()
    {
        if (_closed || _activity.AutoFix is not { } session)
        {
            return;
        }
        if (session.CancelRequested || session.StoppedByDocumentChange || !_host.IsReportDocumentEditable)
        {
            StopAutoFix(session);
            return;
        }

        while (session.CurrentIndex < session.Candidates.Count && session.Candidates[session.CurrentIndex].IsLinkMissing)
        {
            ClashIssue missing = session.Candidates[session.CurrentIndex];
            session.Summary.Record(new ClashAutoFixStepResult(missing, ClashFixOutcome.Skipped, "Связь не найдена."));
            _logger.LogWarning("Clash {Clash}: auto-fix skipped because link is missing", missing.Name);
            session.CurrentIndex++;
            ProgressValue = session.CurrentIndex;
        }
        if (session.CurrentIndex >= session.Candidates.Count)
        {
            FinishAutoFix(session, null);
            return;
        }

        ClashIssue issue = session.Candidates[session.CurrentIndex];
        bool isFirstStep = !session.HasRaisedStep;
        ProgressValue = session.CurrentIndex;
        UpdateProgress();
        if (!_host.TryRaise(new ClashPaneAutoFixStep(issue, session.Settings, isFirstStep, session.WallGroupSettings, () => session.CancelRequested), allowSupersedePreview: true))
        {
            _logger.LogWarning("Auto-fix could not raise step {Index}/{Total} for clash {Clash}: Revit is busy",
                session.CurrentIndex + 1, session.Candidates.Count, issue.Name);
            session.Summary.Cancelled = true;
            FinishAutoFix(session, "Revit занят. Автоисправление остановлено.");
            return;
        }
        session.HasRaisedStep = true;
    }

    private void CancelAutoFix()
    {
        if (_activity.AutoFix is not { } session || session.CancelRequested)
        {
            return;
        }

        session.CancelRequested = true;
        IsAutoFixCancelling = true;
        _logger.LogInformation("Auto-fix cancellation requested after {Processed}/{Total}",
            session.Summary.Processed, session.Candidates.Count);
        UpdateProgress();
    }

    private void HandleAutoFixUpdate(ClashAutoFixSession session, ClashAutoFixStepResult step, ClashPaneUpdate update)
    {
        if (update.MissingLinks is { } missingLinks)
        {
            ApplyMissingLinks(missingLinks, update.ReplaceMissingLinks);
        }

        if (_closed)
        {
            CancelAutoFixNow(session);
            return;
        }

        if (!step.Aborted)
        {
            session.Summary.Record(step);
            if (step.ReadyToResolve)
            {
                session.ToResolve.Add(step.Issue);
            }
            if (step.Forbidden)
            {
                session.ToActivate.Add(step.Issue);
            }
            session.CurrentIndex++;
            ProgressValue = session.CurrentIndex;
        }

        if (step.Aborted || session.CancelRequested || session.StoppedByDocumentChange || !_host.IsReportDocumentEditable)
        {
            StopAutoFix(session);
        }
        else if (session.CurrentIndex >= session.Candidates.Count)
        {
            FinishAutoFix(session, null);
        }
        else
        {
            // Post so the current ExternalEvent finishes cleanly before raising the next step.
            _host.Post(RaiseNextAutoFixStep);
        }

        UpdateProgress();
    }

    private void StopAutoFix(ClashAutoFixSession session)
    {
        session.Summary.Cancelled = true;
        string? note = session.StoppedByDocumentChange || !_host.IsReportDocumentEditable
            ? "Автоисправление остановлено: модель недоступна для редактирования."
            : null;
        FinishAutoFix(session, note);
    }

    private void FinishAutoFix(ClashAutoFixSession session, string? extraNote)
    {
        _activity.EndAutoFix();
        IsAutoFixRunning = false;
        IsAutoFixCancelling = false;

        if (session.Summary.HasModelChanges && _host.IsReportDocumentActive && !_closed)
        {
            // Post so the current ExternalEvent finishes before raising the final view refresh.
            _host.Post(() =>
            {
                if (!_closed && _activity.AutoFix is null && _host.IsReportDocumentActive)
                {
                    _ = _host.TryRaise(new ClashPaneRefreshView(), allowSupersedePreview: true);
                }
            });
        }

        if (session.ToResolve.Count + session.ToActivate.Count > 0 && !_closed)
        {
            IEnumerable<ClashIssue> resolved = session.ToResolve
                .SelectMany(issue => issue.WithInner())
                .Where(row => row.HasStatusCell && NeedsResolvedWrite(row))
                .Distinct(new SameRow());
            (ClashTest Test, ClashIssue Row)[] writes = WithTests(resolved);
            (ClashTest Test, ClashIssue Row)[] activations = ForbiddenRows(session.ToActivate);
            if (writes.Length + activations.Length > 0)
            {
                _activity.BeginStatusWrite(ClashStatusWriteKind.Batch);
                UpdateActions();
                UpdateProgress();
                // Each write stands on its own: one the report refuses leaves the other its chance.
                var saves = new ClashStatusWrite[] { new(ClashStatus.Resolved, writes), new(ClashStatus.Active, activations) };
                _resolution = _statusWriter.SaveAsync(session.ReportPath, saves, outcomes => CompleteAutoFixStatuses(session, outcomes, extraNote));
                return;
            }
        }

        CompleteAutoFixUi(session, extraNote);
    }

    // The outcomes come in the order the statuses were written: the resolved rows, then the forbidden ones.
    private void CompleteAutoFixStatuses(ClashAutoFixSession session, IReadOnlyList<ClashStatusWrite> outcomes, string? extraNote)
    {
        _activity.EndStatusWrite();
        if (_closed)
        {
            return;
        }

        (ClashStatusWrite resolved, ClashStatusWrite activated) = (outcomes[0], outcomes[1]);
        if (resolved.Failure is not null)
        {
            session.Summary.HtmlSaveError = true;
        }
        else if (resolved.Rows.Length > 0)
        {
            foreach ((_, ClashIssue row) in resolved.Rows)
            {
                row.MarkedResolved = true;
            }
            session.Summary.MarkedResolved = session.ToResolve.Count;
            _logger.LogInformation("Auto-fix marked {Count} clash(es) ({Rows} row(s)) resolved in {Path}",
                session.ToResolve.Count, resolved.Rows.Length, session.ReportPath);
        }

        if (activated.Failure is not null)
        {
            session.Summary.HtmlSaveError = true;
        }
        else if (activated.Rows.Length > 0)
        {
            session.Summary.MarkedActive = session.ToActivate.Count(issue => ForbiddenRows([issue]).Length > 0);
            foreach ((_, ClashIssue row) in activated.Rows)
            {
                row.MarkedStatus = ClashStatus.Active;
            }
            _logger.LogInformation("Auto-fix marked forbidden clash(es) active in {Path}: {Clashes}",
                session.ReportPath, string.Join(", ", activated.Rows.Select(item => item.Row.Name)));
        }

        CompleteAutoFixUi(session, extraNote);
    }

    private void CompleteAutoFixUi(ClashAutoFixSession session, string? extraNote)
    {
        string summary = session.Summary.FormatSummary();
        if (!string.IsNullOrWhiteSpace(extraNote))
        {
            summary = $"{extraNote} {summary}";
        }
        _logger.LogInformation("Auto-fix finished: {Summary}", summary);
        _resolvedNotice = (summary, session.Summary.Severity);
        _openingPreview = null;
        _selectionPreviews.Clear();
        RefreshIssues();
        SetStatus(summary, session.Summary.Severity);
        UpdateActions();
        UpdateProgress();
    }

    private void OnLinkSearchRequested(ClashPaneRequest request, ClashElement[] missing, string?[] anchorPaths) =>
        _ = SearchLinksAsync(request, missing, anchorPaths);

    // Disk search for links absent from Manage Links runs off the Revit thread; the request is raised again with the files found.
    private async Task SearchLinksAsync(ClashPaneRequest request, ClashElement[] missing, string?[] anchorPaths)
    {
        object search = new();
        _activity.BeginLinkSearch(search);
        IReadOnlyList<ClashTest> report = _reportTests;
        Dictionary<ClashElement, string[]>? files = null;
        string[] activeAnchors = anchorPaths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Cast<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _logger.LogInformation("Link search start: targets=[{Targets}], anchors=[{Anchors}]",
            string.Join(", ", missing.Select(item => item.RevitPath ?? item.SourceModel)),
            string.Join("; ", activeAnchors));

        try
        {
            var results = await Task.Run(() => missing.Select(item =>
            {
                var stopwatch = Stopwatch.StartNew();
                string[] matches = LinkFileSearch.Find(item.RevitPath, item.SourceModel, activeAnchors);
                return (Item: item, Matches: matches, ElapsedMs: stopwatch.ElapsedMilliseconds);
            }).ToArray()).ConfigureAwait(false);

            files = new Dictionary<ClashElement, string[]>(results.Length);
            foreach (var result in results)
            {
                files[result.Item] = result.Matches;
                string source = result.Item.RevitPath ?? result.Item.SourceModel ?? "-";
                string foundList = result.Matches.Length == 0 ? "-" : string.Join("; ", result.Matches);
                if (result.Matches.Length == 1)
                {
                    _logger.LogInformation("Link search {Source}: 1 match in {ElapsedMs}ms -> {Files}",
                        source, result.ElapsedMs, foundList);
                }
                else
                {
                    _logger.LogWarning("Link search {Source}: {Count} match(es) in {ElapsedMs}ms -> {Files}",
                        source, result.Matches.Length, result.ElapsedMs, foundList);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not search for clash links {Sources}", string.Join(", ", missing.Select(item => item.RevitPath ?? item.SourceModel)));
        }

        _host.Post(() => FinishLinkSearch(search, request, report, files));
    }

    private void FinishLinkSearch(object search, ClashPaneRequest request, IReadOnlyList<ClashTest> report,
        Dictionary<ClashElement, string[]>? files)
    {
        if (!_activity.EndLinkSearch(search))
        {
            return;
        }

        if (!ReferenceEquals(_reportTests, report))
        {
            _logger.LogInformation("Link search discarded: report changed");
            return;
        }
        string retry = request is ClashPaneFocus ? "повторите переход" : "загрузите отчёт снова";
        if (!_host.IsReportDocumentActive)
        {
            _logger.LogInformation("Link search discarded: active document changed");
            if (request is ClashPaneLoadLinks links)
            {
                _activity.WaitingLinksSummary = links.Summary;
                retry = "связи загрузятся";
            }
            SetStatus($"Откройте модель отчёта и {retry}.", ClashMessageSeverity.Warning);
            return;
        }
        if (files is null)
        {
            SetStatus("Не удалось найти связи. Подробности в журнале.", ClashMessageSeverity.Error);
            return;
        }
        if (!ReportBusy())
        {
            RaiseView(request with { LinkFiles = files }, $"Revit занят — {retry}.", busySeverity: ClashMessageSeverity.Warning);
        }
    }

    private bool ReportBusy(ClashWaitTolerance tolerance = ClashWaitTolerance.None)
    {
        if (!_activity.IsBusy(Queue, tolerance))
        {
            return false;
        }

        SetStatus("Дождитесь завершения текущей операции.", ClashMessageSeverity.Warning);
        return true;
    }

    private void RaiseView(ClashPaneRequest request, string busyMessage, bool allowSupersedePreview = false, ClashMessageSeverity busySeverity = ClashMessageSeverity.Info)
    {
        if (!_host.TryRaise(request, allowSupersedePreview))
        {
            SetStatus(busyMessage, busySeverity);
        }
        else if (request is not ClashPanePreview)
        {
            if (request is not ClashPaneClearHighlight)
            {
                _resolvedNotice = null;
            }
            _activity.ForgetSelectionPreview();
        }
        UpdateProgress();
    }

    private void SetStatus(string message, ClashMessageSeverity severity = ClashMessageSeverity.Info)
    {
        StatusText = message;
        StatusSeverity = severity;
    }

    // Changing a filter refreshes the list once. The caller's property name goes to the change notice.
    private void SetFilter(ref bool field, bool value, string indicator, [CallerMemberName] string? name = null)
    {
        if (Set(ref field, value, name))
        {
            RaiseChanged(indicator);
            RefreshIssues();
        }
    }

    // One report file of a multi-file import: its tests, its clashes of the open model, and what already ran for it.
    private sealed class LoadedReport
    {
        public required string Path { get; init; }
        public required IReadOnlyList<ClashTest> Tests { get; init; }

        /// <summary>Every row of the file, including other models' clashes: the link search reads them.</summary>
        public required ClashIssue[] ReportIssues { get; init; }

        /// <summary>The file's clashes that involve the open model, in report order.</summary>
        public required ClashIssue[] ProjectIssues { get; init; }

        public ClashWallScanSnapshot? WallScan;
        public bool HasCurrentWallScan;
        public Dictionary<ClashGroupKey, int> ClashCounts = new();
        public bool HasListPlacement;

        /// <summary>The link handler has answered since the file was selected; before that "not missing" proves nothing.</summary>
        public bool LinksChecked;
    }
}
