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
using System.Windows.Input;
using DocumentClosingEventArgs = Autodesk.Revit.DB.Events.DocumentClosingEventArgs;
using ViewActivatedEventArgs = Autodesk.Revit.UI.Events.ViewActivatedEventArgs;

namespace ClashWorksModule.Ui;

public sealed partial class ClashReviewPane : UserControl, IDockablePaneProvider, IDisposable
{
    public static DockablePaneId PaneId { get; } = new(new Guid("644B6C35-1AD5-4E4D-A2B0-7053A43133F5"));

    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashReviewPane>();
    private readonly UIControlledApplication _application;
    private readonly ClashFocusHandler _focusHandler;
    private readonly ExternalEvent _focusEvent;
    private string? _reportPath;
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
        _application.ControlledApplication.DocumentClosing += OnDocumentClosing;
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
        _application.ControlledApplication.DocumentClosing -= OnDocumentClosing;
        _focusHandler.Dispose();
        _focusEvent.Dispose();
    }

    private void OnViewActivated(object? sender, ViewActivatedEventArgs args)
    {
        Document? document = args.CurrentActiveView?.Document;
        _activeDocument = document is { IsValidObject: true, IsFamilyDocument: false } ? document : null;
    }

    private void OnDocumentClosing(object? sender, DocumentClosingEventArgs args)
    {
        _focusHandler.ClearOverlayForDocument(args.Document);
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

            // Read the model identity before any field changes: it throws on a closed document.
            var projectKey = ClashFocusHandler.GetProjectKey(document);
            foreach (ClashIssue issue in tests.SelectMany(test => test.Issues))
            {
                issue.LinkFile = issue.FindLinkFile(projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
            }
            _reportPath = dialog.FileName;
            _reportDocument = document;
            _projectKey = projectKey;
            Tests.ItemsSource = tests;
            Tests.SelectedItem = tests.FirstOrDefault(test => test.Issues.Any(IsInProject)) ?? tests[0];
            int issueCount = tests.Sum(test => test.Issues.Count);
            int projectCount = tests.Sum(test => test.Issues.Count(IsInProject));
            string summary = $"{Path.GetFileName(dialog.FileName)} · проверок: {tests.Count} · коллизий этой модели: {projectCount} из {issueCount}";
            _logger.LogInformation("Clash report {Path} loaded for model {Model}: tests={Tests}, clashes={Total}, inModel={InModel}",
                dialog.FileName, _projectKey.Value.ModelName, tests.Count, issueCount, projectCount);
            if (projectCount == 0)
            {
                _logger.LogWarning("Clash report {Path} has no clashes for model {Model}", dialog.FileName, _projectKey.Value.ModelName);
                summary += $"\nВ отчёте нет коллизий модели {_projectKey.Value.ModelName}. Откройте модель из отчёта и загрузите его снова.";
            }
            else
            {
                summary += "\nДвойной клик или Enter по строке — показать коллизию в 3D.";
            }
            SetStatus(summary);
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
        ZoomClashZoneButton.IsEnabled = _reportDocument is not null && issue is not null;
        ResolveButton.IsEnabled = _reportPath is not null && issue is { HasStatusCell: true } && issue.Status != ClashStatus.Resolved;
    }

    private void FocusIssue(object sender, RoutedEventArgs args) => RaiseFocus(ClashFocusMode.LocalElement);

    private void FocusClashZone(object sender, RoutedEventArgs args) => RaiseFocus(ClashFocusMode.ClashZone);

    private void RaiseFocus(ClashFocusMode mode)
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

        _focusHandler.Request = new ClashFocusRequest(_reportDocument, issue, mode);
        ExternalEventRequest status = _focusEvent.Raise();
        if (status is not ExternalEventRequest.Accepted)
        {
            _focusHandler.Request = null;
            _logger.LogWarning("Clash {Clash}: focus request was not accepted ({Status})", issue.Name, status);
            SetStatus("Revit занят. Повторите переход к коллизии.");
        }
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
        if (_reportPath is null || Tests.SelectedItem is not ClashTest test || Issues.SelectedItem is not ClashIssue issue)
        {
            return;
        }

        try
        {
            ClashReportReader.MarkResolved(_reportPath, test, issue);
            issue.MarkedResolved = true;
            RefreshIssues();
            _logger.LogInformation("Clash {Clash} marked resolved in {Path}", issue.Name, _reportPath);
            SetStatus($"{issue.Name} отмечена решённой в отчёте {Path.GetFileName(_reportPath)}.");
        }
        catch (InvalidDataException ex)
        {
            _logger.LogWarning(ex, "Clash report {Path} changed since import", _reportPath);
            SetStatus("Отчёт изменился после загрузки. Загрузите его снова.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Could not save resolution for clash {Clash} to {Path}", issue.Name, _reportPath);
            SetStatus("Не удалось записать статус в отчёт. Проверьте, что файл доступен для записи и не сохраняется другим пользователем, и повторите.");
        }
    }

    private void SetStatus(string message) => StatusLine.Text = message;
}
