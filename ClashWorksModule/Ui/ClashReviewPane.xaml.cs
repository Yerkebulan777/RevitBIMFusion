using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using ClashWorksModule.Revit;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ViewActivatedEventArgs = Autodesk.Revit.UI.Events.ViewActivatedEventArgs;

namespace ClashWorksModule.Ui;

public sealed partial class ClashReviewPane : UserControl, IDockablePaneProvider, IDisposable
{
    public static DockablePaneId PaneId { get; } = new(new Guid("644B6C35-1AD5-4E4D-A2B0-7053A43133F5"));

    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashReviewPane>();
    private readonly UIControlledApplication _application;
    private readonly ClashFocusHandler _focusHandler;
    private readonly ExternalEvent _focusEvent;
    private ClashHistory? _history;
    private Document? _activeDocument;
    private Document? _reportDocument;
    private (string ModelName, string ModelPath, string? CentralPath)? _projectKey;

    public ClashReviewPane(UIControlledApplication application)
    {
        InitializeComponent();
        _application = application;
        _focusHandler = new ClashFocusHandler(SetStatus);
        _focusEvent = ExternalEvent.Create(_focusHandler);
        UpdateActions();
        _application.ViewActivated += OnViewActivated;
    }

    public void SetupDockablePane(DockablePaneProviderData data)
    {
        data.FrameworkElement = this;
        data.InitialState = new DockablePaneState { DockPosition = DockPosition.Right };
        data.VisibleByDefault = false;
    }

    public void Dispose()
    {
        _application.ViewActivated -= OnViewActivated;
        _focusEvent.Dispose();
    }

    private void OnViewActivated(object? sender, ViewActivatedEventArgs args)
    {
        Document? document = args.CurrentActiveView?.Document;
        _activeDocument = document is { IsValidObject: true, IsFamilyDocument: false } ? document : null;
    }

    private void LoadReport(object sender, RoutedEventArgs args)
    {
        if (_activeDocument is not { } document)
        {
            SetStatus("Сначала откройте проект Revit, к которому относится отчёт.");
            return;
        }

        var dialog = new OpenFileDialog { Filter = "Отчёт Navisworks (*.html;*.htm)|*.html;*.htm" };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            IReadOnlyList<ClashTest> tests = ClashReportReader.Read(dialog.FileName, _logger);
            if (tests.Count == 0)
            {
                SetStatus("Коллизии не найдены. Выберите табличный отчёт HTML с идентификаторами элементов Revit.");
                return;
            }

            string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string historyDirectory = Path.Combine(localData, "RevitBIMFusion", "ClashWorks");
            var history = new ClashHistory(dialog.FileName, historyDirectory);
            bool canSaveHistory = history.TryRead(out HashSet<string> resolved, out Exception? historyError);
            if (!canSaveHistory)
            {
                _logger.LogWarning(historyError, "Could not read resolution history for {Path}", dialog.FileName);
            }
            foreach (ClashTest test in tests)
            {
                foreach (ClashIssue issue in test.Issues)
                {
                    issue.LocallyResolved = resolved.Contains(ClashHistory.GetKey(test, issue));
                }
            }

            // Read the model identity before any field changes: it throws on a closed document.
            var projectKey = ClashFocusHandler.GetProjectKey(document);
            _history = canSaveHistory ? history : null;
            _reportDocument = document;
            _projectKey = projectKey;
            Tests.ItemsSource = tests;
            Tests.SelectedItem = tests.FirstOrDefault(test => test.Issues.Any(IsInProject)) ?? tests[0];
            int issueCount = tests.Sum(test => test.Issues.Count);
            int projectCount = tests.Sum(test => test.Issues.Count(IsInProject));
            string summary = $"{Path.GetFileName(dialog.FileName)} · проверок: {tests.Count} · коллизий этой модели: {projectCount} из {issueCount}";
            if (projectCount == 0)
            {
                _logger.LogWarning("Clash report {Path} has no clashes for model {Model}", dialog.FileName, _projectKey.Value.ModelName);
                summary += $"\nВ отчёте нет коллизий модели {_projectKey.Value.ModelName}. Откройте модель из отчёта и загрузите его снова.";
            }
            SetStatus(canSaveHistory ? summary : summary + "\nЛокальная история недоступна. Сохранение отметок отключено.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not import clash report {Path}", dialog.FileName);
            SetStatus("Не удалось загрузить отчёт. Подробности см. в журнале надстройки.");
        }
    }

    private void RefreshIssues(object? sender = null, RoutedEventArgs? args = null)
    {
        ClashIssue? selected = Issues.SelectedItem as ClashIssue;
        ClashIssue[] project = Tests.SelectedItem is ClashTest test ? test.Issues.Where(IsInProject).ToArray() : [];
        ClashIssue[] shown = project.Where(IsStatusSelected).ToArray();
        Issues.ItemsSource = Tests.SelectedItem is null ? null : shown;
        Issues.SelectedItem = selected;
        int open = project.Count(issue => issue.Status != ClashStatus.Resolved);
        IssueCount.Text = Tests.SelectedItem is null ? "" : $"Нерешённых коллизий: {open} из {project.Length} · в списке: {shown.Length}";
        UpdateActions();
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
        ClashIssue? issue = Issues.SelectedItem as ClashIssue;
        FocusButton.IsEnabled = issue is not null;
        ResolveButton.IsEnabled = _history is not null && issue is not null && issue.Status != ClashStatus.Resolved;
    }

    private void FocusIssue(object sender, RoutedEventArgs args)
    {
        if (_reportDocument is null || Issues.SelectedItem is not ClashIssue issue)
        {
            return;
        }
        if (_focusHandler.Request is not null)
        {
            SetStatus("Дождитесь завершения перехода к коллизии.");
            return;
        }

        _focusHandler.Request = (_reportDocument, issue, UseActiveView.IsChecked == true);
        ExternalEventRequest status = _focusEvent.Raise();
        if (status is not ExternalEventRequest.Accepted)
        {
            _focusHandler.Request = null;
            SetStatus("Revit занят. Повторите переход к коллизии.");
        }
    }

    private void ResolveIssue(object sender, RoutedEventArgs args)
    {
        if (_history is null || Tests.SelectedItem is not ClashTest test || Issues.SelectedItem is not ClashIssue issue)
        {
            return;
        }

        try
        {
            _history.MarkResolved(ClashHistory.GetKey(test, issue));
            issue.LocallyResolved = true;
            RefreshIssues();
            SetStatus($"{issue.Name} отмечена решённой.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not save resolution for clash {Clash}", issue.Name);
            SetStatus("Не удалось сохранить статус. Подробности см. в журнале надстройки.");
        }
    }

    private void SetStatus(string message) => StatusLine.Text = message;
}
