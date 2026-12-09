using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using ClashWorksModule.Revit;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using RevitUtils.Helpers;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brushes = System.Windows.Media.Brushes;
using DocumentClosedEventArgs = Autodesk.Revit.DB.Events.DocumentClosedEventArgs;
using ViewActivatedEventArgs = Autodesk.Revit.UI.Events.ViewActivatedEventArgs;

namespace ClashWorksModule.Ui;

public sealed partial class ClashReviewPane : UserControl, IDockablePaneProvider, IDisposable
{
    public static DockablePaneId PaneId { get; } = new(new Guid("644B6C35-1AD5-4E4D-A2B0-7053A43133F5"));

    private const string AutoSymbolLabel = "Авто";
    private const string ListLevelPath = $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.Level)}";
    private static readonly string[] _groupSortPaths =
    [
        $"{ListLevelPath}.{nameof(ClashListLevel.Elevation)}",
        $"{ListLevelPath}.{nameof(ClashListLevel.Label)}",
        $"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupSortName)}",
    ];
    // The tooltip of the opening button while it offers to change the model; set in the XAML.
    private const string ResolvedInPlaceToolTip = "Задание или отверстие уже на месте: нажатие отметит коллизию решённой в отчёте.";
    private const string ImportFailedStatus = "Не удалось загрузить отчёт. Подробности см. в журнале надстройки.";
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashReviewPane>();
    private readonly UIControlledApplication _application;
    private readonly ClashFocusHandler _focusHandler;
    private readonly ExternalEvent _focusEvent;
    private readonly ClashListPlacementHandler _listPlacementHandler;
    private readonly ExternalEvent _listPlacementEvent;
    // Reads the queue again while the progress bar is shown: a handler may end without reporting to the panel.
    private readonly DispatcherTimer _progressTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Brush _captionBrush;
    private readonly object _defaultOpeningToolTip;
    private ClashOpeningSettings _openingSettings;
    private ClashOpeningPreview? _currentOpeningPreview;
    private bool _updatingSettingsUi;
    private bool _cleaningSelection;
    private bool _hasListPlacement;
    private string? _reportPath;
    private IReadOnlyList<ClashTest> _reportTests = [];
    private Document? _activeDocument;
    private Document? _reportDocument;
    // File name of the report parsed off the UI thread, named in the progress caption; null when none is being read.
    private string? _readingReport;
    private ClashViewRequest? _linkSearch;
    private (string ModelName, string ModelPath, string? CentralPath)? _projectKey;

    public ClashReviewPane(UIControlledApplication application)
    {
        InitializeComponent();
        _application = application;
        _captionBrush = OpeningSummary.Foreground;
        _defaultOpeningToolTip = OpeningActionButton.ToolTip;
        _openingSettings = ClashOpeningSettings.Load();
        ApplySettingsToUi();
        _focusHandler = new ClashFocusHandler(HandleFocusUpdate, SearchLinks);
        _focusEvent = ExternalEvent.Create(_focusHandler);
        _listPlacementHandler = new ClashListPlacementHandler(ApplyListPlacement);
        _listPlacementEvent = ExternalEvent.Create(_listPlacementHandler);
        _progressTimer.Tick += (_, _) => UpdateProgress();
        UpdateActions();
        _application.ViewActivated += OnViewActivated;
        _application.ControlledApplication.DocumentClosed += OnDocumentClosed;
    }

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
        data.VisibleByDefault = false;
    }

    public void Dispose()
    {
        _linkSearch = null;
        _progressTimer.Stop();
        _application.ViewActivated -= OnViewActivated;
        _application.ControlledApplication.DocumentClosed -= OnDocumentClosed;
        _listPlacementHandler.Request = null;
        _listPlacementEvent.Dispose();
        _focusHandler.Dispose();
        _focusEvent.Dispose();
    }

    private void HandleFocusUpdate(ClashHandlerUpdate update)
    {
        if (update.StatusMessage is { } status)
        {
            SetStatus(status);
        }
        if (update.MissingLinks is { } missingLinks)
        {
            ApplyMissingLinks(missingLinks, update.ReplaceMissingLinks);
        }
        if (update.UpdateOpeningPreview)
        {
            _currentOpeningPreview = update.OpeningPreview;
        }
        if (update.ResolveIssue is { } resolveIssue)
        {
            ResolveIssueCore(resolveIssue, selectNextUnresolved: true, update.StatusMessage);
        }
        if (update.RegroupList && _reportDocument is { IsValidObject: true } document && _projectKey is { } projectKey)
        {
            _ = RaiseListPlacement(document, _reportTests, projectKey);
        }
        UpdateActions();
    }

    private void ApplyMissingLinks(ClashElement[] missingLinks, bool replace)
    {
        if (_projectKey is not var (modelName, modelPath, centralPath))
        {
            return;
        }

        HashSet<string> missingKeys = ClashIssue.LinkKeys(missingLinks);
        foreach (ClashIssue issue in _reportTests.SelectMany(test => test.Issues))
        {
            bool isMissing = missingKeys.Count > 0 && issue.UsesAnyLink(missingKeys, modelName, modelPath, centralPath);
            if (replace || isMissing)
            {
                issue.IsLinkMissing = isMissing;
            }
        }
        if (_currentOpeningPreview is { Issue.IsLinkMissing: true })
        {
            _currentOpeningPreview = null;
        }
    }

    private bool ClearBlockedSelection()
    {
        ClashIssue[] blocked = Issues.SelectedItems.OfType<ClashIssue>().Where(issue => issue.IsLinkMissing).ToArray();
        if (blocked.Length == 0)
        {
            return false;
        }

        _cleaningSelection = true;
        try
        {
            foreach (ClashIssue item in blocked)
            {
                Issues.SelectedItems.Remove(item);
            }
        }
        finally
        {
            _cleaningSelection = false;
        }
        return true;
    }

    private bool RaiseListPlacement(Document document, IReadOnlyList<ClashTest> tests,
        (string ModelName, string ModelPath, string? CentralPath) projectKey)
    {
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

    private void OnViewActivated(object? sender, ViewActivatedEventArgs args)
    {
        Document? document = args.CurrentActiveView?.Document;
        _activeDocument = document is { IsValidObject: true, IsFamilyDocument: false } ? document : null;
        RestoreViewIfPending();
        UpdateActions();
    }

    private void OnDocumentClosed(object? sender, DocumentClosedEventArgs args)
    {
        _focusHandler.ClearClosedDocuments();
    }

    private void RestoreViewIfPending()
    {
        if (_activeDocument is { } document && _focusHandler.Request is null && _focusHandler.HasPendingRestore(document))
        {
            RaiseViewRequest(new ClashRestoreViewRequest(document), "Коллизия отмечена решённой. Переключите вид, чтобы повторить восстановление.");
        }
    }

    private async void LoadReport(object sender, RoutedEventArgs args)
    {
        if (_activeDocument is not { } document)
        {
            SetStatus("Сначала откройте проект Revit, к которому относится отчёт.");
            return;
        }
        if (_readingReport is not null)
        {
            SetStatus("Дождитесь завершения чтения отчёта.");
            return;
        }

        var dialog = new OpenFileDialog { Filter = "Отчёт Navisworks (*.html;*.htm)|*.html;*.htm" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        // The module's own log, Documents\RevitBIMFusion\Logs\CLASH.
        OpenLog(document);
        string reportPath = dialog.FileName;
        _readingReport = Path.GetFileName(reportPath);
        UpdateProgress();
        IReadOnlyList<ClashTest>? tests = null;
        try
        {
            // Parsing runs off the UI thread, so Revit answers and the progress bar moves while the report is read.
            tests = await Task.Run(() => ClashReportReader.Read(reportPath, _logger)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not import clash report {Path}", reportPath);
        }
        // The import needs the Revit API, which belongs to Revit's main thread.
        _ = Dispatcher.BeginInvoke(new Action(() => ImportReport(document, reportPath, tests)));
    }

    // A null report means the read failed; its reason is already in the log, so only the status is left to show.
    private void ImportReport(Document document, string reportPath, IReadOnlyList<ClashTest>? tests)
    {
        _readingReport = null;
        try
        {
            if (!CommitReportState(document, reportPath, tests, out ClashIssue[] reportIssues, out string summary))
            {
                return;
            }
            QueueReportFollowUps(document, reportPath, reportIssues, summary);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not import clash report {Path}", reportPath);
            SetStatus(ImportFailedStatus);
        }
        finally
        {
            UpdateProgress();
        }
    }

    /// <summary>
    /// Guards, then commits the report into the pane state, shows its issues and raises the grouping request.
    /// <see langword="false"/> when nothing was imported; the status already explains why.
    /// </summary>
    private bool CommitReportState(Document document, string reportPath, IReadOnlyList<ClashTest>? tests,
        out ClashIssue[] reportIssues, out string summary)
    {
        reportIssues = [];
        summary = string.Empty;
        if (tests is null)
        {
            SetStatus(ImportFailedStatus);
            return false;
        }
        if (tests.Count == 0)
        {
            SetStatus("Коллизии не найдены. Выберите табличный отчёт HTML с идентификаторами элементов Revit.");
            return false;
        }
        // The UI stays free while the report is read, so the model may have been closed since.
        if (!document.IsValidObject)
        {
            SetStatus("Модель закрыта во время чтения отчёта. Откройте её и загрузите отчёт снова.");
            return false;
        }
        // Another command may have taken the shared logger while the report was being read.
        OpenLog(document);

        // Read the model identity before any field changes: it throws on a closed document.
        var projectKey = ClashFocusHandler.GetProjectKey(document);
        reportIssues = tests.SelectMany(test => test.Issues).ToArray();
        foreach (ClashIssue issue in reportIssues)
        {
            issue.LinkFile = issue.FindLinkFile(projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
        }
        _reportPath = reportPath;
        _reportTests = tests;
        _reportDocument = document;
        _projectKey = projectKey;
        _currentOpeningPreview = null;
        _hasListPlacement = false;
        string reportName = Path.GetFileName(reportPath);
        ReportHeading.Text = tests.Count == 1 ? tests[0].Name : reportName;
        ReportHeading.Visibility = System.Windows.Visibility.Visible;
        ClashIssue[] projectIssues = reportIssues.Where(IsInProject).ToArray();
        ShowReportIssues(projectIssues);
        int projectCount = projectIssues.Length;
        summary = $"{reportName} · проверок: {tests.Count} · коллизий этой модели: {projectCount} из {reportIssues.Length}";
        _logger.LogInformation("Clash report {Path} loaded for model {Model}: tests={Tests}, clashes={Total}, inModel={InModel}",
            reportPath, projectKey.ModelName, tests.Count, reportIssues.Length, projectCount);
        if (projectCount == 0)
        {
            _logger.LogWarning("Clash report {Path} has no clashes for model {Model}", reportPath, projectKey.ModelName);
            summary += $"\nВ отчёте нет коллизий модели {projectKey.ModelName}. Откройте модель из отчёта и загрузите его снова.";
            return true;
        }

        summary += "\nДвойной клик или Enter по строке — показать коллизию в 3D; повторный — переключить зум элемент/зона.";
        if (!RaiseListPlacement(document, tests, projectKey))
        {
            summary += "\nRevit занят. Чтобы сгруппировать коллизии, загрузите отчёт снова.";
        }
        return true;
    }

    /// <summary>Shows the summary, then queues link loading (or disk search) behind the shown list.</summary>
    private void QueueReportFollowUps(Document document, string reportPath, ClashIssue[] reportIssues, string summary)
    {
        SetStatus(summary);
        (string ModelName, string ModelPath, string? CentralPath) projectKey = _projectKey.GetValueOrDefault();

        // Links load (or are found on disk and added) after the list is shown; a pending request leaves them to the first zoom.
        _focusHandler.ForgetUnresolvedLinks();
        ClashElement[][] linkElements = ClashIssue.FindLinkElements(reportIssues,
            projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
        // The link handler works on the active document, which may have changed while the report was read.
        if (linkElements.Length > 0 && document.Equals(_activeDocument) && _focusHandler.Request is null && _linkSearch is null)
        {
            RaiseViewRequest(new ClashLoadLinksRequest(document, linkElements, reportPath, summary), summary);
        }
    }

    private void ApplyListPlacement(IReadOnlyList<ClashTest> tests)
    {
        if (ReferenceEquals(_reportTests, tests))
        {
            _hasListPlacement = true;
            RefreshIssues();
        }
    }

    private void ShowReportIssues(ClashIssue[] projectIssues)
    {
        for (int index = 0; index < projectIssues.Length; index++)
        {
            projectIssues[index].ListOrder = index;
        }
        Issues.ItemsSource = new ListCollectionView(projectIssues) { Filter = item => item is ClashIssue { IsInner: false } issue && IsStatusSelected(issue) };
        UpdateIssueCount();
        UpdateActions();
    }

    private void RefreshIssues(object? sender = null, RoutedEventArgs? args = null)
    {
        if (Issues.ItemsSource is ListCollectionView view)
        {
            if (_hasListPlacement && view.GroupDescriptions.Count == 0)
            {
                GroupIssues(view);
            }
            else
            {
                view.Refresh();
            }
        }
        UpdateIssueCount();
        UpdateActions();
    }

    private void UpdateIssueCount()
    {
        if (Issues.ItemsSource is not ListCollectionView { SourceCollection: ClashIssue[] project } view)
        {
            IssueCount.Text = "";
            return;
        }

        ClashIssue[] clashes = project.Where(issue => !issue.IsInner).ToArray();
        int open = clashes.Count(issue => issue.Status != ClashStatus.Resolved);
        IssueCount.Text = $"Нерешённых коллизий: {open} из {clashes.Length} · в списке: {view.Count}";
    }

    private static void GroupIssues(ListCollectionView view)
    {
        using (view.DeferRefresh())
        {
            // Preorder rows so WPF can append groups while refreshing the view.
            view.IsDataInGroupOrder = true;
            for (int index = 0; index < _groupSortPaths.Length; index++)
            {
                view.SortDescriptions.Insert(index, new SortDescription(_groupSortPaths[index], ListSortDirection.Ascending));
            }
            view.SortDescriptions.Add(new SortDescription(nameof(ClashIssue.ListOrder), ListSortDirection.Ascending));
            view.GroupDescriptions.Add(new PropertyGroupDescription(ListLevelPath));
            view.GroupDescriptions.Add(new PropertyGroupDescription($"{nameof(ClashIssue.ListPlacement)}.{nameof(ClashListPlacement.GroupName)}")
            {
                StringComparison = StringComparison.OrdinalIgnoreCase,
            });
        }
    }

    private void SortIssues(object sender, DataGridSortingEventArgs args)
    {
        if (Issues.ItemsSource is not ListCollectionView view || string.IsNullOrEmpty(args.Column.SortMemberPath))
        {
            return;
        }

        args.Handled = true;
        string property = args.Column.SortMemberPath;
        var direction = args.Column.SortDirection == ListSortDirection.Ascending
            ? ListSortDirection.Descending : ListSortDirection.Ascending;
        bool addToSort = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        bool grouped = view.GroupDescriptions.Count > 0;
        int firstColumnSort = grouped ? _groupSortPaths.Length : 0;
        using (view.DeferRefresh())
        {
            var sorts = view.SortDescriptions;
            int endColumnSort = grouped ? sorts.Count - 1 : sorts.Count;
            if (!addToSort)
            {
                while (endColumnSort > firstColumnSort)
                {
                    sorts.RemoveAt(--endColumnSort);
                }
            }

            int index = firstColumnSort;
            while (index < endColumnSort && sorts[index].PropertyName != property)
            {
                index++;
            }
            var columnSort = new SortDescription(property, direction);
            if (index == endColumnSort)
            {
                sorts.Insert(index, columnSort);
            }
            else
            {
                sorts[index] = columnSort;
            }
        }
        args.Column.SortDirection = direction;
    }

    // Hides clashes whose elements all belong to other models: the 3D focus cannot reach them.
    private bool IsInProject(ClashIssue issue) =>
        _projectKey is var (name, path, central) && issue.TouchesProject(name, path, central);

    private bool IsStatusSelected(ClashIssue issue) => issue.Status switch
    {
        ClashStatus.New => ShowNew.IsChecked == true,
        ClashStatus.Active => ShowActive.IsChecked == true,
        ClashStatus.Reviewed => ShowReviewed.IsChecked == true,
        ClashStatus.Approved => ShowApproved.IsChecked == true,
        ClashStatus.Resolved => ShowResolved.IsChecked == true,
        _ => ShowUnknown.IsChecked == true,
    };

    private void UpdateActions(object? sender = null, SelectionChangedEventArgs? args = null)
    {
        if (_cleaningSelection)
        {
            return;
        }

        bool removedBlocked = ClearBlockedSelection();
        ClashIssue[] selected = Issues.SelectedItems.OfType<ClashIssue>().ToArray();
        ClashIssue? singleIssue = selected.Length == 1 ? selected[0] : null;
        if (args is not null || removedBlocked)
        {
            ShowPreview(singleIssue?.ImagePath);
        }

        bool editableDocument = _reportDocument is { IsValidObject: true, IsReadOnly: false } project && project.Equals(_activeDocument);
        ResolveButton.IsEnabled = _reportPath is not null && singleIssue is { IsLinkMissing: false }
            && _reportDocument is { } document && document.Equals(_activeDocument) && _focusHandler.CanResolve(document, singleIssue);
        OpeningActionButton.ToolTip = _defaultOpeningToolTip;

        if (selected.Length > 1)
        {
            OpeningSummary.Foreground = _captionBrush;
            OpeningSummary.Text = $"Выбрано коллизий: {selected.Length} · общее отверстие или задание для одной конструкции";
            OpeningSummary.Visibility = System.Windows.Visibility.Visible;
            OpeningActionButton.Content = _openingSettings.LocalHostMode == ClashOpeningMode.Task
                ? $"Общее задание ({selected.Length})"
                : $"Общее задание / отверстие ({selected.Length})";
            OpeningActionButton.IsEnabled = editableDocument
                && selected.All(item => item is { FirstElement: not null, SecondElement: not null, IsLinkMissing: false }
                    && item.Status != ClashStatus.Resolved);
            RefreshSymbolChoices(null);
            return;
        }

        if (singleIssue is not null && _currentOpeningPreview is { } preview && ReferenceEquals(preview.Issue, singleIssue))
        {
            OpeningSummary.Foreground = preview.IsError ? Brushes.Firebrick : _captionBrush;
            OpeningSummary.Text = preview.SummaryText;
            OpeningSummary.Visibility = System.Windows.Visibility.Visible;
            OpeningActionButton.Content = preview.ButtonLabel;
            // An existing task or opening needs nothing but the report entry, so its button waits until the clash can be marked resolved.
            bool canExecute = preview.ResolveOnly
                ? _reportDocument is { IsValidObject: true } report && _focusHandler.CanResolve(report, singleIssue)
                : preview.CanExecute;
            OpeningActionButton.IsEnabled = editableDocument && canExecute && !singleIssue.IsLinkMissing && singleIssue.Status != ClashStatus.Resolved;
            if (preview.ResolveOnly)
            {
                // The caption is the same as right after a placement, where the button is off: the tooltip tells this press resolves.
                OpeningActionButton.ToolTip = ResolvedInPlaceToolTip;
            }
            RefreshSymbolChoices(preview);
            return;
        }

        OpeningSummary.Visibility = System.Windows.Visibility.Collapsed;
        OpeningSummary.Text = "";
        OpeningActionButton.Content = _openingSettings.LocalHostMode == ClashOpeningMode.Task ? "Создать задание" : "Задание / Отверстие";
        OpeningActionButton.IsEnabled = editableDocument
            && singleIssue is { FirstElement: not null, SecondElement: not null, IsLinkMissing: false }
            && singleIssue.Status != ClashStatus.Resolved;
        RefreshSymbolChoices(null);
    }

    private void ExecuteOpening(object sender, RoutedEventArgs args)
    {
        ClashIssue[] selected = Issues.SelectedItems.OfType<ClashIssue>().ToArray();
        if (_reportDocument is not { } document || selected.Length == 0 || !OpeningActionButton.IsEnabled || selected.Any(item => item.IsLinkMissing))
        {
            return;
        }
        if (!TryCommitSettingsFromUi(refreshPreview: false))
        {
            return;
        }
        if (ReportBusyIfRequestPending(allowSupersedePreview: true))
        {
            return;
        }

        // The press means what the button showed: only the report entry while the task or opening is in place.
        bool resolveOnly = selected.Length == 1
            && _currentOpeningPreview is { ResolveOnly: true } preview && ReferenceEquals(preview.Issue, selected[0]);
        RaiseViewRequest(new ClashOpeningExecuteRequest(document, selected, _openingSettings) { ResolveOnly = resolveOnly },
            "Revit занят. Повторите создание задания или отверстия.", allowSupersedePreview: true);
    }

    private void ToggleOpeningSettings(object sender, RoutedEventArgs args)
    {
        OpeningSettingsPanel.Visibility = OpeningSettingsToggle.IsChecked == true
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
    }

    private void OnSettingsKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }
        args.Handled = true;
        _ = TryCommitSettingsFromUi();
    }

    private void OnSettingsChanged(object sender, RoutedEventArgs args) => _ = TryCommitSettingsFromUi();

    private void OnSymbolChoiceChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_updatingSettingsUi || _currentOpeningPreview is not { } preview)
        {
            return;
        }

        string chosen = SymbolChoiceBox.SelectedItem as string ?? AutoSymbolLabel;
        string stored = chosen == AutoSymbolLabel ? "" : chosen;
        _openingSettings = _openingSettings.WithPreferredSymbolName(preview.IsWall, stored);
        SaveAndRefreshOpeningPreview();
    }

    private void ApplySettingsToUi()
    {
        _updatingSettingsUi = true;
        try
        {
            LocalHostModeBox.SelectedIndex = _openingSettings.LocalHostMode == ClashOpeningMode.Task ? 1 : 0;
            PipeClearanceBox.Text = FormatMm(_openingSettings.PipeClearanceMm);
            DuctClearanceBox.Text = FormatMm(_openingSettings.DuctClearanceMm);
            TrayClearanceBox.Text = FormatMm(_openingSettings.TrayClearanceMm);
            SizeStepBox.Text = FormatMm(_openingSettings.SizeStepMm);
            ElevationStepBox.Text = FormatMm(_openingSettings.ElevationStepMm);
            MergeGapBox.Text = FormatMm(_openingSettings.MergeGapMm);
        }
        finally
        {
            _updatingSettingsUi = false;
        }
    }

    private void RefreshSymbolChoices(ClashOpeningPreview? preview)
    {
        _updatingSettingsUi = true;
        try
        {
            if (preview is null || preview.AvailableSymbols.Length == 0)
            {
                SymbolChoiceBox.ItemsSource = new[] { AutoSymbolLabel };
                SymbolChoiceBox.SelectedIndex = 0;
                SymbolChoiceBox.IsEnabled = false;
                return;
            }

            string[] items = new[] { AutoSymbolLabel }.Concat(preview.AvailableSymbols).ToArray();
            SymbolChoiceBox.ItemsSource = items;
            SymbolChoiceBox.IsEnabled = true;
            string preferred = _openingSettings.GetPreferredSymbolName(preview.IsWall);
            string? matched = string.IsNullOrWhiteSpace(preferred)
                ? null
                : preview.AvailableSymbols.FirstOrDefault(name => string.Equals(name, preferred, StringComparison.OrdinalIgnoreCase));
            SymbolChoiceBox.SelectedItem = matched ?? AutoSymbolLabel;
        }
        finally
        {
            _updatingSettingsUi = false;
        }
    }

    private bool TryCommitSettingsFromUi(bool refreshPreview = true)
    {
        if (_updatingSettingsUi)
        {
            return true;
        }

        if (!TryReadLength(PipeClearanceBox.Text, out double pipe)
            || !TryReadLength(DuctClearanceBox.Text, out double duct)
            || !TryReadLength(TrayClearanceBox.Text, out double tray)
            || !TryReadLength(SizeStepBox.Text, out double sizeStep)
            || !TryReadLength(ElevationStepBox.Text, out double elevationStep)
            || !TryReadLength(MergeGapBox.Text, out double mergeGap)
            || sizeStep < 1)
        {
            SettingsValidation.Text = "Зазоры, шаг отметки и порог объединения: 0..10000 мм, шаг размера: 1..10000 мм.";
            SettingsValidation.Visibility = System.Windows.Visibility.Visible;
            return false;
        }

        SettingsValidation.Visibility = System.Windows.Visibility.Collapsed;
        ClashOpeningMode localMode = LocalHostModeBox.SelectedIndex == 1 ? ClashOpeningMode.Task : ClashOpeningMode.Opening;
        ClashOpeningSettings updated = (_openingSettings with
        {
            PipeClearanceMm = pipe,
            DuctClearanceMm = duct,
            TrayClearanceMm = tray,
            SizeStepMm = sizeStep,
            ElevationStepMm = elevationStep,
            MergeGapMm = mergeGap,
            LocalHostMode = localMode,
        }).Sanitize();

        if (updated == _openingSettings)
        {
            return true;
        }

        _openingSettings = updated;
        SaveAndRefreshOpeningPreview(refreshPreview);
        return true;
    }

    private void SaveAndRefreshOpeningPreview(bool refreshPreview = true)
    {
        try
        {
            _openingSettings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save ClashOpening settings");
        }

        if (refreshPreview
            && _currentOpeningPreview is { } preview
            && _reportDocument is { IsValidObject: true } document
            && document.Equals(_activeDocument)
            && _linkSearch is null
            && (_focusHandler.Request is null || _focusHandler.CanSupersedePendingRequest))
        {
            RaiseViewRequest(new ClashOpeningPreviewRequest(document, preview.Issue, _openingSettings),
                "Не удалось обновить предпросмотр отверстия.", allowSupersedePreview: true);
        }
        else
        {
            UpdateActions();
        }
    }

    private static bool TryReadLength(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out value)
        && value is >= 0 and <= 10_000;

    private static string FormatMm(double value) =>
        Math.Round(value, 1).ToString("0.#", CultureInfo.CurrentCulture);

    // Decoding at thumbnail size (and closing the file) keeps selection changes cheap for large report images.
    private void ShowPreview(string? path)
    {
        Preview.Source = null;
        if (path is null)
        {
            return;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = 220;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            Preview.Source = image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not load clash preview {Path}", path);
        }
    }

    // The handler alternates element/clash-zone zoom on repeated requests for the same clash.
    private void FocusIssue(object sender, RoutedEventArgs args)
    {
        if (_reportDocument is null || _reportPath is null || Issues.SelectedItem is not ClashIssue { IsLinkMissing: false } issue)
        {
            return;
        }
        if (ReportBusyIfRequestPending())
        {
            return;
        }

        RaiseViewRequest(new ClashFocusRequest(_reportDocument, issue, _reportPath, _openingSettings), "Revit занят. Повторите переход к коллизии.");
    }

    private bool ReportBusyIfRequestPending(bool allowSupersedePreview = false)
    {
        bool canSupersede = allowSupersedePreview && _focusHandler.CanSupersedePendingRequest;
        if (_linkSearch is null && (_focusHandler.Request is null || canSupersede))
        {
            return false;
        }

        SetStatus("Дождитесь завершения текущей операции ClashWorks.");
        return true;
    }

    // Disk search for links absent from Manage Links runs off the Revit thread; the request is raised again with the files found.
    private async void SearchLinks(ClashViewRequest request, ClashElement[] missing, string?[] anchorPaths)
    {
        _linkSearch = request;
        UpdateProgress();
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

        _ = Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!ReferenceEquals(_linkSearch, request))
            {
                return;
            }

            _linkSearch = null;
            if (!ReferenceEquals(_reportTests, report))
            {
                _logger.LogInformation("Link search discarded: report changed");
                return;
            }
            string retry = request is ClashFocusRequest ? "повторите переход к коллизии" : "загрузите отчёт снова";
            if (_activeDocument is null || !request.Document.Equals(_activeDocument))
            {
                _logger.LogInformation("Link search discarded: active document changed");
                SetStatus($"Откройте модель, для которой загружен этот отчёт, и {retry}.");
                return;
            }
            if (files is null)
            {
                SetStatus("Не удалось выполнить поиск файла связи. Подробности см. в журнале надстройки.");
                return;
            }
            if (!ReportBusyIfRequestPending())
            {
                RaiseViewRequest(request with { LinkFiles = files }, $"Revit занят, {retry}.");
            }
        }));
    }

    private void RaiseViewRequest(ClashViewRequest request, string busyMessage, bool allowSupersedePreview = false)
    {
        bool superseding = allowSupersedePreview && _focusHandler.CanSupersedePendingRequest;
        ClashViewRequest? previous = _focusHandler.Request;
        _focusHandler.Request = request;
        ExternalEventRequest status = _focusEvent.Raise();
        bool accepted = status is ExternalEventRequest.Accepted || (superseding && status is ExternalEventRequest.Pending);
        if (!accepted)
        {
            _focusHandler.Request = superseding ? previous : null;
            _logger.LogWarning("ClashWorks {RequestType} was not accepted ({Status})", request.GetType().Name, status);
            SetStatus(busyMessage);
        }
        UpdateProgress();
    }

    // Names the queued step that takes longest: links over grouping, because the import queues both together.
    private string? QueuedStageCaption()
    {
        if (_readingReport is { } reading)
        {
            return $"Чтение отчёта {reading}…";
        }
        if (_linkSearch is not null)
        {
            return "Поиск файлов связей…";
        }
        if (_focusHandler.Request is ClashLoadLinksRequest links)
        {
            // The first pass loads what Manage Links lists, the second adds what the disk search found.
            return links.LinkFiles is null ? $"Загрузка связей отчёта: {links.Links.Length}…" : "Подключение найденных связей…";
        }
        return _listPlacementHandler.Request is not null ? "Обработка проверок: группировка коллизий по уровням и системам…" : null;
    }

    // Called when work is queued: Revit repaints nothing while a handler runs, so the bar must be up before it starts.
    // The timer repeats it, since a handler that ends without reporting leaves the queue empty but says nothing.
    private void UpdateProgress()
    {
        string? stage = QueuedStageCaption();
        bool busy = stage is not null;
        ProgressPanel.Visibility = busy ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        // The marquee runs only while it is shown: an indeterminate bar keeps animating in a collapsed panel.
        Progress.IsIndeterminate = busy;
        ProgressText.Text = stage ?? "";
        _progressTimer.IsEnabled = busy;
    }

    // The grid is the only way to open a clash, so Enter must work for keyboard and screen-reader users.
    private void FocusIssueOnEnter(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Return)
        {
            return;
        }

        args.Handled = true;
        FocusIssue(sender, args);
    }

    private void ResolveIssue(object sender, RoutedEventArgs args)
    {
        if (Issues.SelectedItem is not ClashIssue { IsLinkMissing: false } issue || ReportBusyIfRequestPending())
        {
            return;
        }

        ResolveIssueCore(issue, selectNextUnresolved: false, prefixMessage: null);
    }

    private void ResolveIssueCore(ClashIssue issue, bool selectNextUnresolved, string? prefixMessage)
    {
        if (_reportPath is not { } reportPath || _reportDocument is not { } document || !document.Equals(_activeDocument))
        {
            return;
        }

        ClashTest? test = _reportTests.FirstOrDefault(candidate => candidate.Issues.Any(row => ReferenceEquals(row, issue)));
        if (test is null)
        {
            return;
        }

        // A failed write into the report goes to the module's own log, even if another command took the shared logger since.
        OpenLog(document);
        if (!_focusHandler.TryResolve(document, issue, () => issue.SaveResolution(row => TrySaveResolution(reportPath, test, row))))
        {
            return;
        }

        string names = string.Join(", ", new[] { issue }.Concat(issue.Inner).Select(row => row.Name));
        _logger.LogInformation("Clash {Clash} marked resolved in {Path}", names, reportPath);
        string resolvedText = $"{names}: отмечено решённым в отчёте {Path.GetFileName(reportPath)}.";
        SetStatus(string.IsNullOrWhiteSpace(prefixMessage) ? resolvedText : $"{prefixMessage} {resolvedText}");
        _currentOpeningPreview = null;
        RestoreViewIfPending();

        ClashIssue? nextIssue = selectNextUnresolved
            ? Issues.Items.OfType<ClashIssue>()
                .SkipWhile(candidate => !ReferenceEquals(candidate, issue))
                .Skip(1)
                .FirstOrDefault(candidate => candidate.Status != ClashStatus.Resolved && !candidate.IsLinkMissing)
            : null;

        RefreshIssues();
        if (nextIssue is not null)
        {
            Issues.SelectedItem = nextIssue;
            Issues.ScrollIntoView(nextIssue);
        }
    }

    // Unlike a command, which lets a logger that cannot open fail it, the panel goes on: its report import and resolution
    // must survive that, so the failure is logged to whatever logger is left and shown nowhere else.
    private static void OpenLog(Document document)
    {
        try
        {
            _ = ClashLog.Activate(document.Title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogError(ex, "Could not open the ClashWorks log for model {Model}", document.Title);
        }
    }

    private bool TrySaveResolution(string reportPath, ClashTest test, ClashIssue issue)
    {
        try
        {
            ClashReportReader.MarkResolved(reportPath, test, issue);
            return true;
        }
        catch (InvalidDataException ex)
        {
            _logger.LogWarning(ex, "Clash report {Path} changed since import", reportPath);
            SetStatus("Отчёт изменился после загрузки. Загрузите его снова.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not save resolution for clash {Clash} to {Path}", issue.Name, reportPath);
            SetStatus("Не удалось записать статус в отчёт. Проверьте, что файл доступен для записи и не сохраняется другим пользователем, и повторите.");
        }

        return false;
    }

    private void SetStatus(string message) => StatusLine.Text = message;
}
