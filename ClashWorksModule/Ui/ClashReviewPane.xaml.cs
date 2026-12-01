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

    public ClashReviewPane(UIControlledApplication application)
    {
        InitializeComponent();
        _application = application;
        _focusHandler = new ClashFocusHandler(SetStatus);
        _focusEvent = ExternalEvent.Create(_focusHandler);
        Statuses.SelectedIndex = 0;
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
            IReadOnlyList<ClashTest> tests = ClashReportReader.Read(dialog.FileName);
            if (tests.Count == 0)
            {
                SetStatus("Коллизии с Revit Element ID не найдены. Выберите HTML (табличный) с колонками идентификаторов элементов.");
                return;
            }

            string localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string historyDirectory = Path.Combine(localData, "RevitBIMFusion", "ClashWorks");
            var history = new ClashHistory(dialog.FileName, historyDirectory);
            HashSet<string> resolved = history.Read();
            foreach (ClashTest test in tests)
            {
                foreach (ClashIssue issue in test.Issues)
                {
                    issue.LocallyResolved = resolved.Contains(ClashHistory.GetKey(test, issue));
                }
            }

            _history = history;
            _reportDocument = document;
            Tests.ItemsSource = tests;
            Tests.SelectedIndex = 0;
            int issueCount = tests.Sum(test => test.Issues.Count);
            SetStatus($"{Path.GetFileName(dialog.FileName)} · проверок: {tests.Count} · коллизий: {issueCount}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not import clash report {Path}", dialog.FileName);
            SetStatus($"Не удалось загрузить отчёт. {ex.Message}");
        }
    }

    private void RefreshIssues(object? sender = null, SelectionChangedEventArgs? args = null)
    {
        ClashIssue? selected = Issues.SelectedItem as ClashIssue;
        string? filter = (Statuses.SelectedItem as ComboBoxItem)?.Tag as string;
        if (Tests.SelectedItem is not ClashTest test)
        {
            Issues.ItemsSource = null;
        }
        else if (Enum.TryParse(filter, out ClashStatus status))
        {
            Issues.ItemsSource = test.Issues.Where(issue => issue.Status == status).ToArray();
        }
        else if (filter == "All")
        {
            Issues.ItemsSource = test.Issues.ToArray();
        }
        else
        {
            Issues.ItemsSource = test.Issues.Where(issue => issue.Status is not ClashStatus.Approved and not ClashStatus.Resolved).ToArray();
        }
        Issues.SelectedItem = selected;
        UpdateActions();
    }

    private void UpdateActions(object? sender = null, SelectionChangedEventArgs? args = null)
    {
        ClashIssue? issue = Issues.SelectedItem as ClashIssue;
        FocusButton.IsEnabled = issue is not null;
        ResolveButton.IsEnabled = issue is not null && issue.Status != ClashStatus.Resolved;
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
            _logger.LogWarning(ex, "Could not save resolution for clash {Clash}", issue.Name);
            SetStatus($"Не удалось сохранить статус. {ex.Message}");
        }
    }

    private void SetStatus(string message) => StatusLine.Text = message;
}
