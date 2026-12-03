using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using ClashWorksModule.Revit;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using RevitUtils.Helpers;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using DocumentClosedEventArgs = Autodesk.Revit.DB.Events.DocumentClosedEventArgs;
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
    private ClashViewRequest? _linkSearch;
    private (string ModelName, string ModelPath, string? CentralPath)? _projectKey;

    public ClashReviewPane(UIControlledApplication application)
    {
        InitializeComponent();
        _application = application;
        _focusHandler = new ClashFocusHandler(message =>
        {
            SetStatus(message);
            UpdateActions();
        }, SearchLinks);
        _focusEvent = ExternalEvent.Create(_focusHandler);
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
        _application.ViewActivated -= OnViewActivated;
        _application.ControlledApplication.DocumentClosed -= OnDocumentClosed;
        _focusHandler.Dispose();
        _focusEvent.Dispose();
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
                summary += "\nДвойной клик или Enter по строке — показать коллизию в 3D; повторный — переключить зум элемент/зона.";
            }
            SetStatus(summary);

            // Links load (or are found on disk and added) after the list is shown; a pending request leaves them to the first zoom.
            _focusHandler.ForgetUnresolvedLinks();
            ClashElement[][] linkElements = ClashIssue.FindLinkElements(tests.SelectMany(test => test.Issues),
                projectKey.ModelName, projectKey.ModelPath, projectKey.CentralPath);
            if (linkElements.Length > 0 && _focusHandler.Request is null && _linkSearch is null)
            {
                RaiseViewRequest(new ClashLoadLinksRequest(document, linkElements, dialog.FileName, summary), summary);
            }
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
        if (args is not null)
        {
            ShowPreview(issue?.ImagePath);
        }
        // Enabled only for the selected clash that was zoomed to, so a clash is never resolved unseen.
        ResolveButton.IsEnabled = _reportPath is not null && issue is not null
            && _reportDocument is { } document && document.Equals(_activeDocument) && _focusHandler.CanResolve(document, issue);
        OpeningTaskButton.IsEnabled = issue is { FirstElement: not null, SecondElement: not null }
            && issue.Status != ClashStatus.Resolved && _reportDocument is { IsValidObject: true, IsReadOnly: false } project
            && project.Equals(_activeDocument);
    }

    private void CreateOpeningTask(object sender, RoutedEventArgs args)
    {
        if (_reportDocument is not { } document || Issues.SelectedItem is not ClashIssue issue || !OpeningTaskButton.IsEnabled)
        {
            return;
        }
        if (ReportBusyIfRequestPending())
        {
            return;
        }

        RaiseViewRequest(new ClashOpeningTaskRequest(document, issue), "Revit занят. Повторите создание задания.");
    }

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
        if (_reportDocument is null || _reportPath is null || Issues.SelectedItem is not ClashIssue issue)
        {
            return;
        }
        if (ReportBusyIfRequestPending())
        {
            return;
        }

        RaiseViewRequest(new ClashFocusRequest(_reportDocument, issue, _reportPath), "Revit занят. Повторите переход к коллизии.");
    }

    private bool ReportBusyIfRequestPending()
    {
        if (_focusHandler.Request is null && _linkSearch is null)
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
        var report = Tests.ItemsSource;
        Dictionary<ClashElement, string[]>? files = null;
        try
        {
            files = await Task.Run(() => missing.ToDictionary(item => item, item => LinkFileSearch.Find(item.RevitPath, item.SourceModel, anchorPaths)))
                .ConfigureAwait(false);
            foreach (KeyValuePair<ClashElement, string[]> pair in files)
            {
                _logger.LogInformation("Link search for {Source} found {Count} file(s): {Files}",
                    pair.Key.RevitPath ?? pair.Key.SourceModel, pair.Value.Length, string.Join("; ", pair.Value));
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
            if (!ReferenceEquals(Tests.ItemsSource, report))
            {
                return;
            }
            string retry = request is ClashFocusRequest ? "повторите переход к коллизии" : "загрузите отчёт снова";
            if (_activeDocument is null || !request.Document.Equals(_activeDocument))
            {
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

    private void RaiseViewRequest(ClashViewRequest request, string busyMessage)
    {
        _focusHandler.Request = request;
        ExternalEventRequest status = _focusEvent.Raise();
        if (status is not ExternalEventRequest.Accepted)
        {
            _focusHandler.Request = null;
            _logger.LogWarning("ClashWorks {RequestType} was not accepted ({Status})", request.GetType().Name, status);
            SetStatus(busyMessage);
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
        if (_reportPath is not { } reportPath || Tests.SelectedItem is not ClashTest test || Issues.SelectedItem is not ClashIssue issue
            || _reportDocument is not { } document || !document.Equals(_activeDocument))
        {
            return;
        }

        if (ReportBusyIfRequestPending())
        {
            return;
        }

        if (!_focusHandler.TryResolve(document, issue, () => TrySaveResolution(reportPath, test, issue)))
        {
            return;
        }

        _logger.LogInformation("Clash {Clash} marked resolved in {Path}", issue.Name, reportPath);
        SetStatus($"{issue.Name} отмечена решённой в отчёте {Path.GetFileName(reportPath)}.");
        RestoreViewIfPending();
        RefreshIssues();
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
