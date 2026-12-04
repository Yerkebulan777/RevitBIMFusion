using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using Path = System.IO.Path;

namespace ClashWorksModule.Revit;

internal abstract record ClashViewRequest(Document Document)
{
    /// <summary>RVT files found on disk for links missing from Manage Links; null until the background search has run.</summary>
    internal IReadOnlyDictionary<ClashElement, string[]>? LinkFiles { get; init; }
}

internal sealed record ClashFocusRequest(Document Document, ClashIssue Issue, string ReportPath, ClashOpeningSettings OpeningSettings) : ClashViewRequest(Document);

internal sealed record ClashRestoreViewRequest(Document Document) : ClashViewRequest(Document);

internal sealed record ClashOpeningPreviewRequest(Document Document, ClashIssue Issue, ClashOpeningSettings OpeningSettings) : ClashViewRequest(Document);

internal sealed record ClashOpeningExecuteRequest(Document Document, IReadOnlyList<ClashIssue> Issues, ClashOpeningSettings OpeningSettings)
    : ClashViewRequest(Document)
{
    /// <summary>The button promised only the report entry, for a task or opening that was in place when it was pressed.</summary>
    public bool ResolveOnly { get; init; }
}

internal sealed record ClashHandlerUpdate(string? StatusMessage, ClashOpeningPreview? OpeningPreview, bool UpdateOpeningPreview, ClashIssue? AutoResolveIssue = null);

/// <summary>Loads or adds, after import, the links the report's clashes need, so the first zoom does not wait for them.</summary>
/// <remarks>Each group is one link model's report elements; a found file is added when it holds any of them.</remarks>
internal sealed record ClashLoadLinksRequest(Document Document, ClashElement[][] Links, string ReportPath, string Summary) : ClashViewRequest(Document);

internal sealed class ClashFocusHandler(
    Action<ClashHandlerUpdate> reportUpdate,
    Action<ClashViewRequest, ClashElement[], string?[]> searchLinks) : IExternalEventHandler, IDisposable
{
    private sealed record LoadedLink(RevitLinkInstance Instance, Document Document, Transform Transform, string ModelName, string ModelPath, string? CentralPath);

    private sealed record LinkedClashElement(RevitLinkInstance Instance, Element Element, Transform Transform);

    private sealed record FocusGeometryResult(Box3D FocusBox, ClashOverlayGeometry? Overlay, ClashOpeningPreview? OpeningPreview);

    private sealed record PreparedPreview(View3D View, ClashVisibilityResult Visibility, ClashOverlayGeometry? Overlay, ClashOpeningPreview? OpeningPreview, ClashFocusMode Mode);

    // The phase is the one of the view the clash is shown on: a task matched by geometry must belong to it.
    private sealed record FocusOpeningContext(Document Document, ClashIssue Issue, ClashOpeningSettings Settings, ElementId? PhaseId);

    private sealed record ProjectIdentity(string ModelName, string ModelPath, string? CentralPath);

    private sealed record FocusGeometryInput(
        string Clash,
        IReadOnlyList<Element> LocalElements,
        IReadOnlyList<LinkedClashElement> LinkedElements,
        Box3D LocalBox,
        Box3D? ClashPoint,
        ClashFocusMode Mode,
        FocusOpeningContext OpeningContext);

    private sealed class CollectedClashElements : IDisposable
    {
        private readonly List<List<LoadedLink>> _retiredLoadedLinks = [];

        public List<Element> LocalElements { get; } = [];
        public List<List<LinkedClashElement>> LinkedGroups { get; } = [];
        public List<RevitLinkInstance> MatchedLinkInstances { get; } = [];
        public List<string> Skipped { get; } = [];
        public List<ClashElement> MissingLinks { get; } = [];
        public int MissingInLoadedLinkCount { get; set; }
        public int MissingLinkItemCount { get; set; }
        public List<LoadedLink>? LoadedLinks { get; set; }

        public void ClearIssueResults()
        {
            LocalElements.Clear();
            LinkedGroups.Clear();
            MatchedLinkInstances.Clear();
            Skipped.Clear();
            MissingLinks.Clear();
            MissingInLoadedLinkCount = 0;
            MissingLinkItemCount = 0;
        }

        public void Reset()
        {
            ClearIssueResults();
            if (LoadedLinks is not null)
            {
                _retiredLoadedLinks.Add(LoadedLinks);
                LoadedLinks = null;
            }
        }

        public void Dispose()
        {
            DisposeLoadedLinks(LoadedLinks);
            LoadedLinks = null;
            foreach (List<LoadedLink> retired in _retiredLoadedLinks)
            {
                DisposeLoadedLinks(retired);
            }
            _retiredLoadedLinks.Clear();
        }
    }

    private const double ElementMarginMm = 1000.0;
    private const double ClashZoneMarginMm = 300.0;
    private const double MaxClearanceGapMm = 2000.0;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashFocusHandler>();
    private readonly ClashLinkOverlayServer _overlayServer = new();
    private readonly ClashReviewSession<Document, ElementId> _review = new();
    // Links whose disk search or add already failed for this report: repeat zooms skip the search and the RVT load.
    private readonly HashSet<string> _unresolvedLinks = new(StringComparer.OrdinalIgnoreCase);
    private Document? _lastFocusedDocument;
    private ElementId? _lastFocusedViewId;
    private ClashIssue? _lastFocusedIssue;
    private ClashOverlayGeometry? _lastBaseOverlay;

    public ClashViewRequest? Request { get; set; }

    public bool CanSupersedePendingRequest => Request is ClashOpeningPreviewRequest;

    public string GetName() => "RevitBIMFusion.ClashWorks";

    public bool HasPendingRestore(Document document) => _review.HasPendingRestore(document);

    public bool CanResolve(Document document, ClashIssue issue) =>
        document.IsValidObject && document.ActiveView is { } view && _review.CanResolve(document, view.Id, issue);

    public bool TryResolve(Document document, ClashIssue issue, Func<bool> save) =>
        document.IsValidObject && document.ActiveView is { } view && _review.TryResolve(document, view.Id, issue, save);

    public void ClearClosedDocuments()
    {
        foreach (Document document in _review.RemoveClosedProjects(document => !document.IsValidObject))
        {
            _overlayServer.ClearForDocument(document);
            if (_lastFocusedDocument is not null && _lastFocusedDocument.Equals(document))
            {
                ClearFocusedOverlay();
            }
        }
    }

    public void ForgetUnresolvedLinks() => _unresolvedLinks.Clear();

    public void Dispose() => _overlayServer.Dispose();

    public void Execute(UIApplication application)
    {
        if (Request is not { } request)
        {
            return;
        }

        bool restoring = false;
        ClashHandlerUpdate? pendingUpdate = null;
        bool showMissingLinksDialog = false;
        string[] missingLinkNames = [];
        try
        {
            // Every request logs to Documents\RevitBIMFusion\Logs\CLASH, reopened when another command took the shared logger.
            _ = ClashLog.Activate(request.Document is { IsValidObject: true } loggedDocument ? loggedDocument.Title : "");

            UIDocument? uiDocument = ActiveDocumentHelper.GetActiveDocumentOrNull(application);
            if (uiDocument is not null && HasPendingRestore(uiDocument.Document))
            {
                restoring = true;
                RestoreView(uiDocument);
                restoring = false;
            }

            if (uiDocument is null || !request.Document.IsValidObject || !uiDocument.Document.Equals(request.Document))
            {
                if (request is ClashFocusRequest focus)
                {
                    _logger.LogWarning("Clash {Clash}: the active document is not the one the report was loaded for", focus.Issue.Name);
                }
                if (request is ClashFocusRequest or ClashOpeningExecuteRequest)
                {
                    pendingUpdate = new ClashHandlerUpdate("Откройте модель, для которой загружен этот отчёт.", null, false);
                }
                return;
            }

            if (request is ClashFocusRequest focusRequest)
            {
                pendingUpdate = Focus(uiDocument, focusRequest);
            }
            else if (request is ClashOpeningPreviewRequest previewRequest)
            {
                pendingUpdate = HandleOpeningPreview(uiDocument, previewRequest);
            }
            else if (request is ClashOpeningExecuteRequest executeRequest)
            {
                pendingUpdate = HandleOpeningExecute(uiDocument, executeRequest);
            }
            else if (request is ClashLoadLinksRequest links)
            {
                (pendingUpdate, missingLinkNames) = LoadReportLinks(links);
                showMissingLinksDialog = missingLinkNames.Length > 0;
            }
        }
        catch (ClashOpeningException ex)
        {
            // The panel shows the message; this is the only line written for the rejection, with what explains it.
            string details = ex.Details is { } value ? $" ({value})" : "";
            _logger.LogWarning(ex, "ClashWorks {RequestType} rejected: {Message}{Details}", request.GetType().Name, ex.Message, details);
            pendingUpdate = new ClashHandlerUpdate(ex.Message, null, false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "ClashWorks failed to execute {RequestType}", request.GetType().Name);
            string message = restoring
                ? "Коллизия отмечена решённой. Не удалось завершить восстановление вида. Подробности см. в журнале надстройки."
                : request is ClashOpeningExecuteRequest
                    ? "Не удалось создать задание или отверстие. Подробности см. в журнале надстройки."
                    : "Не удалось показать коллизию. Подробности см. в журнале надстройки.";
            pendingUpdate = new ClashHandlerUpdate(message, null, false);
        }
        finally
        {
            Request = null;
        }

        if (pendingUpdate is not null)
        {
            reportUpdate(pendingUpdate);
        }
        if (showMissingLinksDialog)
        {
            TaskDialog.Show("ClashWorks", $"Не найдены связи:\n\n{string.Join("\n", missingLinkNames)}");
        }
    }

    // Pass 1 loads Manage Links entries and hands links absent from the project to the disk search;
    // pass 2 (LinkFiles set) adds each link found exactly once, then reports only what is still missing.
    private (ClashHandlerUpdate? Update, string[] MissingNames) LoadReportLinks(ClashLoadLinksRequest request)
    {
        Document document = request.Document;
        if (document.IsReadOnly)
        {
            return (null, []);
        }

        var checks = request.Links
            .Select(group => (Item: group[0], Group: group, Check: LinkHelper.EnsureLinkLoaded(document, group[0].RevitPath, group[0].SourceModel, _logger, "report import")))
            .ToArray();
        int loaded = checks.Count(pair => pair.Check.Status == LinkFileStatus.LoadedNow);
        string summary = loaded > 0 ? $"{request.Summary}\nСвязи отчёта загружены: {loaded}" : request.Summary;
        var notInProject = checks.Where(pair => pair.Check.Status == LinkFileStatus.NotInProject).ToArray();
        if (notInProject.Length > 0 && request.LinkFiles is null)
        {
            var (_, modelPath, centralPath) = GetProjectKey(document);
            List<LoadedLink> links = GetLoadedLinks(document);
            try
            {
                searchLinks(request with { Summary = summary }, notInProject.Select(pair => pair.Item).ToArray(),
                    GetAnchorPaths(request.ReportPath, modelPath, centralPath, links));
            }
            finally
            {
                DisposeLoadedLinks(links);
            }
            return (new ClashHandlerUpdate($"{summary}\nПоиск файлов связей в папках отчёта и проекта: {notInProject.Length}…", null, false), []);
        }

        int added = 0;
        foreach (var (item, group, _) in notInProject)
        {
            string[] candidates = request.LinkFiles!.TryGetValue(item, out string[]? files) ? files : [];
            // All the link's report elements vote, so one deleted element does not reject the whole link.
            if (candidates.Length == 1 && TryAddLink(document, candidates[0], group.Select(element => element.Id).ToArray()))
            {
                added++;
            }
            else
            {
                _unresolvedLinks.Add(Source(item));
            }
        }

        // "Found" uses zoom's rule (a placed loaded instance), so a loaded but unplaced link is reported too.
        // Reasons are already logged by EnsureLinkLoaded, the disk search and TryAddLink; the user sees file names only.
        List<LoadedLink> placed = GetLoadedLinks(document);
        string[] names;
        try
        {
            names = checks
                .Where(pair => !placed.Any(link => pair.Item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath)))
                .Select(pair => LinkFileName(pair.Item))
                .ToArray();
        }
        finally
        {
            DisposeLoadedLinks(placed);
        }
        _logger.LogInformation("Report links checked: {Count}, loaded now: {Loaded}, added: {Added}, missing: {Missing}",
            checks.Length, loaded, added, string.Join(", ", names));

        string status = summary + (added > 0 ? $"\nСвязи подключены автоматически: {added}" : "");
        if (names.Length > 0)
        {
            status += $"\nНе найдены связи: {string.Join(", ", names)}";
        }
        return (new ClashHandlerUpdate(status, null, false), names);
    }

    // The only form in which a link is named to the user.
    private static string LinkFileName(ClashElement item) => LinkFileRules.GetModelName(Source(item));

    private static string?[] GetAnchorPaths(string reportPath, string modelPath, string? centralPath, IEnumerable<LoadedLink> links) =>
        new[] { reportPath, centralPath, modelPath }
            .Concat(links.SelectMany(link => new[] { link.CentralPath, link.ModelPath }))
            .ToArray();

    internal static (string ModelName, string ModelPath, string? CentralPath) GetProjectKey(Document document) => (
        ClashReportReader.GetExportModelName(document.Title) ?? document.Title,
        document.PathName,
        FilePathHelper.TryGetCentralModelPath(document, _logger));

    private ClashHandlerUpdate Focus(UIDocument uiDocument, ClashFocusRequest focusRequest)
    {
        ClashIssue issue = focusRequest.Issue;
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            _logger.LogWarning("Clash {Clash}: document {Model} is read-only or a family", issue.Name, document.Title);
            return new ClashHandlerUpdate("Для перехода к коллизии нужен редактируемый проект Revit.", null, false);
        }

        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        var project = new ProjectIdentity(modelName, modelPath, centralPath);
        using var collected = new CollectedClashElements();
        CollectElements(document, issue, project, collected);

        // Each missing link is checked against Manage Links and the disk; listed but unloaded links are loaded here.
        Dictionary<string, LinkFileCheck> linkChecks = collected.MissingLinks.ToDictionary(
            Source, item => LinkHelper.EnsureLinkLoaded(document, item.RevitPath, item.SourceModel, _logger, issue.Name));
        int autoLoaded = linkChecks.Values.Count(check => check.Status == LinkFileStatus.LoadedNow);
        string? addedLinkPath = null;
        if (collected.LocalElements.Count > 0 && collected.MissingLinks.Count == 1
            && linkChecks[Source(collected.MissingLinks[0])].Status == LinkFileStatus.NotInProject
            && !_unresolvedLinks.Contains(Source(collected.MissingLinks[0])))
        {
            ClashElement missing = collected.MissingLinks[0];
            if (focusRequest.LinkFiles is not { } found)
            {
                searchLinks(focusRequest, [missing], GetAnchorPaths(focusRequest.ReportPath, modelPath, centralPath, collected.LoadedLinks ?? []));
                return new ClashHandlerUpdate($"Поиск файла связи {LinkFileName(missing)}…", null, false);
            }
            // The search and TryAddLink log why a link was not added; the local element is still zoomed to below.
            string[] candidates = found.TryGetValue(missing, out string[]? files) ? files : [];
            if (candidates.Length == 1 && TryAddLink(document, candidates[0], [missing.Id]))
            {
                addedLinkPath = candidates[0];
            }
            else
            {
                _unresolvedLinks.Add(Source(missing));
            }
        }

        if (autoLoaded > 0 || addedLinkPath is not null)
        {
            // A freshly loaded link turns missing elements into linked ones, so collect again.
            collected.Reset();
            CollectElements(document, issue, project, collected);
        }
        _logger.LogDebug(
            "Clash {Clash} in {Model}: local={Local}, linkedGroups={Linked}, skipped={Skipped}, missingLinks={Missing}, loadedLinks={LoadedLinks}",
            issue.Name, modelName, collected.LocalElements.Count, collected.LinkedGroups.Count, collected.Skipped.Count,
            collected.MissingLinks.Count, collected.LoadedLinks?.Count ?? 0);

        string missingLinkNames = string.Join(", ", collected.MissingLinks.Select(LinkFileName));
        if (collected.MissingLinks.Count > 0)
        {
            _logger.LogWarning("Clash {Clash} in {Model}: links not loaded: {Links}; loaded links: {LoadedPaths}",
                issue.Name, modelName, string.Join(", ", collected.MissingLinks.Select(Source)),
                string.Join(", ", (collected.LoadedLinks ?? []).Select(link => link.ModelPath)));
            if (collected.LocalElements.Count == 0)
            {
                return new ClashHandlerUpdate($"Не найдена связь: {missingLinkNames}. Коллизия {issue.Name} не показана.", null, true);
            }
        }

        Box3D? localBox = CombineHostBoxes(collected.LocalElements, collected.Skipped);
        if (collected.Skipped.Count > 0)
        {
            string reasons = string.Join(", ", collected.Skipped);
            _logger.LogWarning("Clash {Clash} in {Model} has skipped items: {Reasons}", issue.Name, modelName, reasons);
        }
        if (localBox is not { } localBounds)
        {
            _logger.LogWarning("Clash {Clash} in {Model}: no element with geometry in the active project (touchesProject={Touches})",
                issue.Name, modelName, issue.TouchesProject(modelName, modelPath, centralPath));
            if (issue.TouchesProject(modelName, modelPath, centralPath))
            {
                return new ClashHandlerUpdate("В активном проекте не найдены элементы коллизии с геометрией.", null, true);
            }
            string[] sources = new[] { issue.FirstElement, issue.SecondElement }
                .OfType<ClashElement>()
                .Where(item => (item.RevitPath ?? item.SourceModel) is not null)
                .Select(LinkFileName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string message = sources.Length == 0
                ? "В активном проекте не найдены элементы коллизии с геометрией."
                : $"Коллизия {issue.Name} относится к другой модели: {string.Join(", ", sources)}. Откройте её или загрузите как связь.";
            return new ClashHandlerUpdate(message, null, true);
        }

        List<LinkedClashElement> linkedElements = SelectBestLinkedElements(collected.LinkedGroups, localBounds);
        RevitLinkInstance[] visibleLinks = linkedElements.Count > 0
            ? linkedElements.Select(item => item.Instance).Distinct().ToArray()
            : collected.MatchedLinkInstances.Distinct().ToArray();
        Element[] linkedElementList = linkedElements.Select(item => item.Element).ToArray();
        Box3D? clashPoint = ToInternalPoint(document, issue.PointMeters, localBounds);
        using var sectionBox = new BoundingBoxXYZ();

        ClashOpeningPreview? latestPreview = null;
        var openingContext = new FocusOpeningContext(document, issue, focusRequest.OpeningSettings, PhaseId: null);
        string statusMessage = _review.Show<PreparedPreview>(document, uiDocument.ActiveView.Id, issue,
            () => uiDocument.Selection.GetElementIds().ToArray(), Prepare, Show);
        return new ClashHandlerUpdate(statusMessage, latestPreview, true);

        (ElementId ViewId, PreparedPreview Preview) Prepare(ClashReviewSession<Document, ElementId>.FocusPlan plan)
        {
            var geometryInput = new FocusGeometryInput(
                issue.Name, collected.LocalElements, linkedElements, localBounds, clashPoint, plan.Mode, openingContext);
            FocusGeometryResult geometry = ComputeFocusGeometry(geometryInput);
            sectionBox.Min = new XYZ(geometry.FocusBox.MinX, geometry.FocusBox.MinY, geometry.FocusBox.MinZ);
            sectionBox.Max = new XYZ(geometry.FocusBox.MaxX, geometry.FocusBox.MaxY, geometry.FocusBox.MaxZ);
            View3D? existingPreview = plan.PreviewViewId?.ToElement<View3D>(document);
            (View3D view, ClashVisibilityResult visibility) = TransactionHelper.CreateTransaction(document, "Показать коллизию", () =>
            {
                View3D target = existingPreview ?? ClashReviewView.GetOrCreate(document, plan.OriginalViewId);
                // A crop left on a reused Navisworks view would cut the clash out of the zoomed section box.
                if (target.CropBoxActive)
                {
                    target.CropBoxActive = false;
                }
                target.IsSectionBoxActive = true;
                target.SetSectionBox(sectionBox);
                ElementId sectionBoxCategoryId = BuiltInCategory.OST_SectionBox.ToElementId();
                try
                {
                    if (target.CanCategoryBeHidden(sectionBoxCategoryId) && !target.GetCategoryHidden(sectionBoxCategoryId))
                    {
                        target.SetCategoryHidden(sectionBoxCategoryId, true);
                    }
                }
                catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
                {
                    _logger.LogWarning(ex, "Could not hide the section box outline on view {ViewName}", target.Name);
                }

                ClashVisibilityResult ensuredVisibility = ClashViewVisibility.EnsureVisible(
                    issue.Name, document, target, collected.LocalElements, visibleLinks, linkedElementList);
                ClashElementColorizer.Apply(document, target, collected.LocalElements);
                return (target, ensuredVisibility);
            });
            // The opening preview is computed before this view is activated: its phase comes from here, not from the view active meanwhile.
            openingContext = openingContext with { PhaseId = ViewPhaseId(view) };
            return (view.Id, new PreparedPreview(view, visibility, geometry.Overlay, geometry.OpeningPreview, plan.Mode));
        }

        (bool Zoomed, string Message) Show(PreparedPreview preview)
        {
            ClashVisibilityResult visibility = preview.Visibility;
            latestPreview = preview.OpeningPreview;
            _lastFocusedDocument = document;
            _lastFocusedViewId = preview.View.Id;
            _lastFocusedIssue = issue;
            _lastBaseOverlay = preview.Overlay;

            ClashOverlayGeometry? sceneOverlay = ClashGeometryExtractor.WithPreviewSegments(preview.Overlay, preview.OpeningPreview?.PreviewSegments);
            if (sceneOverlay is not null)
            {
                _overlayServer.SetScene(document, preview.View.Id, sceneOverlay);
            }
            else
            {
                _overlayServer.Clear();
            }

            // Zoom only after the view window is current and repainted; a zoom issued while it is still opening is lost.
            if (!ViewHelper.ActivateAndRefresh(uiDocument, preview.View, _logger))
            {
                _overlayServer.Clear();
                ClearFocusedOverlay();
                latestPreview = null;
                return (false, "Не удалось открыть вид коллизии. Подробности см. в журнале надстройки.");
            }
            ElementId[] ids = collected.LocalElements.Select(element => element.Id).ToArray();
            uiDocument.Selection.SetElementIds(ids);
            bool zoomed = ViewHelper.ZoomToBox(uiDocument, preview.View, sectionBox);
            if (!zoomed)
            {
                _logger.LogWarning("Clash {Clash}: no open window for view {View}, zoom skipped", issue.Name, preview.View.Name);
            }
            uiDocument.UpdateAllOpenViews();
            uiDocument.RefreshActiveView();
            LogUndrawnElements(document, preview.View, issue.Name, collected.LocalElements);

            string summary = linkedElements.Count > 0
                ? $"{issue.Name} · локальных: {ids.Length}, из связи: {linkedElements.Count}"
                : $"{issue.Name} · выбрано элементов: {ids.Length}";
            if (linkedElements.Count > 0 && preview.Overlay is null)
            {
                summary += " · не удалось подсветить элемент связи (нет геометрии)";
            }
            if (visibility.ClosedWorksets.Length > 0)
            {
                summary += $" · откройте рабочий набор: {string.Join(", ", visibility.ClosedWorksets)}";
            }
            if (visibility.BlockedByView)
            {
                summary += " · связь или категория скрыты на виде (проверьте шаблон вида)";
            }
            if (collected.MissingInLoadedLinkCount > 0)
            {
                summary += " · элемент не найден в загруженной связи (возможно, удалён)";
            }
            if (!zoomed)
            {
                summary += " · вид не удалось вписать, повторите";
            }
            if (autoLoaded > 0)
            {
                summary += $" · связь загружена автоматически: {autoLoaded}";
            }
            if (addedLinkPath is not null)
            {
                summary += $" · связь подключена автоматически: {Path.GetFileName(addedLinkPath)}";
            }
            if (collected.MissingLinks.Count > 0)
            {
                summary += $" · не найдена связь: {missingLinkNames}";
            }
            _logger.LogInformation("Clash {Clash} shown in {Model}: mode={Mode}, local={Local}, linked={Linked}, overlayTriangles={Triangles}, zoomed={Zoomed}, skipped={Skipped}",
                issue.Name, modelName, preview.Mode, ids.Length, linkedElements.Count, preview.Overlay?.Triangles.Count ?? 0, zoomed, collected.Skipped.Count);
            if (collected.Skipped.Count > collected.MissingInLoadedLinkCount + collected.MissingLinkItemCount)
            {
                summary += " · часть коллизии недоступна в активной модели";
            }
            return (zoomed, summary);
        }
    }

    private ClashHandlerUpdate? HandleOpeningPreview(UIDocument uiDocument, ClashOpeningPreviewRequest request)
    {
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            _logger.LogInformation("Clash {Clash}: opening preview skipped, the document is read-only or a family", request.Issue.Name);
            return null;
        }

        using var collected = new CollectedClashElements();
        if (TryResolveIssuePair(document, request.Issue, collected, out string pairError) is not { } pair)
        {
            _logger.LogWarning("Clash {Clash}: opening preview dropped: {Reason}", request.Issue.Name, pairError);
            return new ClashHandlerUpdate(null, null, true);
        }

        // The solids the pair search resolved are measured afresh; the phase is the one of the view the clash is shown on.
        var previewRequest = new OpeningPreviewRequest(document, request.Issue, pair.First, pair.Second, request.OpeningSettings, ReviewPhaseId(document));
        ClashOpeningPreview? preview = ClashOpeningTask.TryBuildPreview(previewRequest);
        if (_lastFocusedDocument is not null && _lastFocusedDocument.Equals(document)
            && _lastFocusedViewId is { } viewId && ReferenceEquals(_lastFocusedIssue, request.Issue))
        {
            ClashOverlayGeometry? sceneOverlay = ClashGeometryExtractor.WithPreviewSegments(_lastBaseOverlay, preview?.PreviewSegments);
            if (sceneOverlay is not null)
            {
                _overlayServer.SetScene(document, viewId, sceneOverlay);
            }
            else
            {
                _overlayServer.Clear();
            }
            uiDocument.RefreshActiveView();
        }
        return new ClashHandlerUpdate(null, preview, true);
    }

    private ClashHandlerUpdate HandleOpeningExecute(UIDocument uiDocument, ClashOpeningExecuteRequest request)
    {
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return new ClashHandlerUpdate("Для создания задания или отверстия нужен редактируемый проект Revit.", null, false);
        }

        using var collected = new CollectedClashElements();
        var resolvedPairs = new List<(ClashOpeningElement First, ClashOpeningElement Second)>(request.Issues.Count);
        foreach (ClashIssue issue in request.Issues)
        {
            collected.ClearIssueResults();
            if (TryResolveIssuePair(document, issue, collected, out string error) is not { } pair)
            {
                return new ClashHandlerUpdate(error, null, false);
            }
            resolvedPairs.Add(pair);
        }

        ClashIssue? singleIssue = request.Issues.Count == 1 ? request.Issues[0] : null;
        string clash = singleIssue is { } only ? only.Name : $"{request.Issues.Count} clashes";
        var planRequest = new OpeningPlanRequest(document, resolvedPairs, request.OpeningSettings, clash, ReviewPhaseId(document));
        ClashOpeningExecutionResult result = ClashOpeningTask.Execute(uiDocument, planRequest, singleIssue, request.ResolveOnly);
        if (result.Succeeded
            && _lastFocusedDocument is not null && _lastFocusedDocument.Equals(document)
            && _lastFocusedViewId is { } viewId)
        {
            if (_lastBaseOverlay is not null)
            {
                _overlayServer.SetScene(document, viewId, _lastBaseOverlay);
            }
            else
            {
                _overlayServer.Clear();
            }
            uiDocument.RefreshActiveView();
        }

        // A task or opening that was already in place is resolved by the press itself; after a placement the setting decides.
        ClashIssue? autoResolve = null;
        bool resolveRequested = result.ResolveNow || request.OpeningSettings.AutoResolveAfterCreate;
        if (result.Succeeded && resolveRequested && singleIssue is not null && CanResolve(document, singleIssue))
        {
            autoResolve = singleIssue;
        }
        if (result.ResolveNow && singleIssue is not null && autoResolve is null)
        {
            _logger.LogWarning(
                "Clash {Clash}: the task or opening is already in place, but the clash cannot be marked resolved: {Reason}",
                singleIssue.Name, _review.WhyNotResolvable(document, document.ActiveView?.Id ?? ElementId.InvalidElementId, singleIssue));
        }
        return new ClashHandlerUpdate(result.Message, result.UpdatedPreview, singleIssue is not null, autoResolve);
    }

    // The phase of the view the clash is shown on; tasks matched by geometry must belong to it. While the plan is built the
    // active view can be another one (the preview is computed before the review view opens), so the review view is asked first.
    private ElementId? ReviewPhaseId(Document document)
    {
        View view = document.ActiveView;
        if (_lastFocusedDocument is not null && _lastFocusedDocument.Equals(document) && _lastFocusedViewId is { } focused)
        {
            view = focused.ToElement<View>(document) ?? view;
        }
        return ViewPhaseId(view);
    }

    // The phase a view shows; null when it has none and so shows them all.
    private static ElementId? ViewPhaseId(View? view) =>
        view?.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId() is { } phaseId && phaseId != ElementId.InvalidElementId
            ? phaseId
            : null;

    private static (ClashOpeningElement First, ClashOpeningElement Second)? TryResolveIssuePair(Document document, ClashIssue issue, CollectedClashElements collected, out string error)
    {
        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        var project = new ProjectIdentity(modelName, modelPath, centralPath);
        CollectElements(document, issue, project, collected);

        if (collected.MissingLinks.Count > 0)
        {
            int autoLoaded = collected.MissingLinks.Count(item =>
                LinkHelper.EnsureLinkLoaded(document, item.RevitPath, item.SourceModel, _logger, issue.Name).Status == LinkFileStatus.LoadedNow);
            if (autoLoaded > 0)
            {
                collected.Reset();
                CollectElements(document, issue, project, collected);
            }
        }

        if (collected.MissingLinks.Count > 0)
        {
            string missingNames = string.Join(", ", collected.MissingLinks.Select(LinkFileName));
            error = $"Не найдена связь: {missingNames}.";
            return null;
        }

        var elements = new List<ClashOpeningElement>(2);
        foreach (Element local in collected.LocalElements)
        {
            elements.Add(new ClashOpeningElement(local));
        }

        if (collected.LinkedGroups.Count > 0)
        {
            if (collected.LinkedGroups.All(group => group.Count == 1))
            {
                foreach (List<LinkedClashElement> group in collected.LinkedGroups)
                {
                    elements.Add(new ClashOpeningElement(group[0].Element, group[0].Instance, group[0].Transform));
                }
            }
            else if (collected.LocalElements.Count > 0
                && CombineHostBoxes(collected.LocalElements, collected.Skipped) is { } localBounds)
            {
                List<LinkedClashElement> bestLinked = SelectBestLinkedElements(collected.LinkedGroups, localBounds);
                foreach (LinkedClashElement linked in bestLinked)
                {
                    elements.Add(new ClashOpeningElement(linked.Element, linked.Instance, linked.Transform));
                }
            }
        }

        if (elements.Count != 2)
        {
            error = "Для задания или отверстия нужны два однозначно найденных элемента.";
            return null;
        }

        error = "";
        return (elements[0], elements[1]);
    }

    private void ClearFocusedOverlay()
    {
        _lastFocusedDocument = null;
        _lastFocusedViewId = null;
        _lastFocusedIssue = null;
        _lastBaseOverlay = null;
    }

    private static void CollectElements(Document document, ClashIssue issue, ProjectIdentity project, CollectedClashElements state)
    {
        AddElement(issue.FirstElement, itemNumber: 1);
        AddElement(issue.SecondElement, itemNumber: 2);

        void AddElement(ClashElement? item, int itemNumber)
        {
            if (item is null)
            {
                state.Skipped.Add($"item {itemNumber} has no Revit ID");
                return;
            }
            if (!ElementIdHelper.TryCreate(item.Id, out ElementId id))
            {
                state.Skipped.Add($"item {itemNumber} ID {item.Id} is out of range");
                return;
            }
            if (item.MatchesProject(project.ModelName, project.ModelPath, project.CentralPath))
            {
                Element? element = id.ToElement<Element>(document);
                if (element is null or RevitLinkInstance or ElementType)
                {
                    state.Skipped.Add($"item {itemNumber} ID {item.Id} is not a local element instance (found {element?.GetType().Name ?? "nothing"})");
                }
                else if (!state.LocalElements.Any(existing => existing.Id == id))
                {
                    state.LocalElements.Add(element);
                }
                return;
            }

            state.LoadedLinks ??= GetLoadedLinks(document);
            bool linkLoaded = false;
            var candidates = new List<LinkedClashElement>();
            var misses = new List<string>();
            foreach (LoadedLink link in state.LoadedLinks)
            {
                if (!item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath))
                {
                    continue;
                }

                linkLoaded = true;
                state.MatchedLinkInstances.Add(link.Instance);

                Element? linked = id.ToElement<Element>(link.Document);
                if (linked is not null and not RevitLinkInstance and not ElementType)
                {
                    candidates.Add(new LinkedClashElement(link.Instance, linked, link.Transform));
                }
                else
                {
                    misses.Add($"{link.ModelPath} -> {linked?.GetType().Name ?? "nothing"}");
                }
            }

            if (candidates.Count > 0)
            {
                state.LinkedGroups.Add(candidates);
                return;
            }

            string source = Source(item);
            state.Skipped.Add(linkLoaded
                ? $"item {itemNumber} ID {item.Id} not found in loaded {source} ({string.Join("; ", misses)})"
                : $"item {itemNumber} ID {item.Id} is from {source}");
            if (linkLoaded)
            {
                state.MissingInLoadedLinkCount++;
            }
            // A loaded link that lacks the element is a deleted element, not a missing link.
            else if (item.RevitPath is not null || item.SourceModel is not null)
            {
                state.MissingLinkItemCount++;
                if (!state.MissingLinks.Any(missing => Source(missing) == source))
                {
                    state.MissingLinks.Add(item);
                }
            }
        }
    }

    private static Box3D? CombineHostBoxes(IEnumerable<Element> elements, List<string> skipped)
    {
        Box3D? combined = null;
        foreach (Element element in elements)
        {
            Box3D? box = ClashGeometryExtractor.TryGetHostBox(element);
            if (box is null)
            {
                long id = ElementIdHelper.GetRaw(element.Id);
                skipped.Add($"element ID {id} has no model bounding box");
                continue;
            }

            combined = combined is { } current ? current.Union(box.Value) : box.Value;
        }

        return combined;
    }

    private static List<LinkedClashElement> SelectBestLinkedElements(IReadOnlyList<List<LinkedClashElement>> linkedGroups, Box3D localBox)
    {
        var selected = new List<LinkedClashElement>(linkedGroups.Count);
        foreach (List<LinkedClashElement> group in linkedGroups)
        {
            LinkedClashElement chosen = PickClosestCandidate(group, localBox);
            bool duplicate = selected.Any(existing =>
                existing.Element.Id == chosen.Element.Id
                && existing.Element.Document.Equals(chosen.Element.Document)
                && existing.Transform.AlmostEqual(chosen.Transform));
            if (!duplicate)
            {
                selected.Add(chosen);
            }
        }

        return selected;
    }

    private static LinkedClashElement PickClosestCandidate(List<LinkedClashElement> candidates, Box3D localBox)
    {
        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        var withBoxes = new List<(LinkedClashElement Candidate, Box3D Box)>(candidates.Count);
        foreach (LinkedClashElement candidate in candidates)
        {
            if (ClashGeometryExtractor.TryGetHostBox(candidate.Element, candidate.Transform) is { } box)
            {
                withBoxes.Add((candidate, box));
            }
        }

        if (withBoxes.Count == 0)
        {
            return candidates[0];
        }

        Box3D[] boxes = withBoxes.Select(item => item.Box).ToArray();
        int bestIndex = ClashSectionBoxMath.PickClosestBoxIndex(localBox, boxes);
        return bestIndex >= 0 ? withBoxes[bestIndex].Candidate : candidates[0];
    }

    private static FocusGeometryResult ComputeFocusGeometry(FocusGeometryInput input)
    {
        double elementMarginFeet = UnitManager.MmToFoot(ElementMarginMm);
        double clashZoneMarginFeet = UnitManager.MmToFoot(ClashZoneMarginMm);
        double maxClearanceGapFeet = UnitManager.MmToFoot(MaxClearanceGapMm);

        var extracted = new List<ExtractedElementGeometry>();
        var intersectionSolids = new List<Solid>();

        try
        {
            if (input.LinkedElements.Count > 0)
            {
                Box3D? linkedBox = null;
                var linkedSolids = new List<Solid>();
                var linkedMeshes = new List<(Mesh Mesh, Transform? Transform)>();

                foreach (LinkedClashElement linked in input.LinkedElements)
                {
                    if (ClashGeometryExtractor.TryGetHostBox(linked.Element, linked.Transform) is { } box)
                    {
                        linkedBox = linkedBox is { } current ? current.Union(box) : box;
                    }

                    ExtractedElementGeometry geom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(linked.Element, linked.Transform);
                    extracted.Add(geom);
                    linkedSolids.AddRange(geom.Solids);
                    linkedMeshes.AddRange(geom.Meshes);
                }

                var localSolids = new List<Solid>();
                bool localHasMeshes = false;
                foreach (Element localElement in input.LocalElements)
                {
                    ExtractedElementGeometry geom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(localElement);
                    extracted.Add(geom);
                    localSolids.AddRange(geom.Solids);
                    if (geom.Meshes.Count > 0)
                    {
                        localHasMeshes = true;
                    }
                }

                (List<Solid> solids, Box3D? intersectionBox) = ClashGeometryExtractor.TryComputeSolidIntersections(localSolids, linkedSolids);
                intersectionSolids.AddRange(solids);

                Box3D focusBox = input.Mode == ClashFocusMode.ClashZone
                    ? ClashSectionBoxMath.ComputeFocusBox(input.LocalBox, linkedBox, intersectionBox, clashZoneMarginFeet, maxClearanceGapFeet)
                    : input.LocalBox.Expand(elementMarginFeet);
                LogZone(input.Clash, input.Mode, input.LocalBox, linkedBox, intersectionBox, focusBox);
                ClashOverlayGeometry? overlay = ClashGeometryExtractor.BuildOverlayGeometry(linkedSolids, linkedMeshes, linkedBox, intersectionSolids, focusBox);

                ClashOpeningPreview? openingPreview = null;
                if (input.LocalElements.Count == 1 && input.LinkedElements.Count == 1
                    && ClashOpeningTask.IsOpeningPair(input.LocalElements[0], input.LinkedElements[0].Element))
                {
                    bool hasIntersection = intersectionSolids.Any(solid => Math.Abs(solid.Volume) > ClashOpeningGeometry.MinimumIntersectionVolume);
                    var preExtracted = new PreExtractedClashSolids(
                        input.LocalElements[0], localSolids, localHasMeshes,
                        input.LinkedElements[0].Element, linkedSolids, linkedMeshes.Count > 0,
                        hasIntersection);
                    // The solids the zoom extracted are reused, together with the phase of the review view.
                    var previewRequest = new OpeningPreviewRequest(
                        input.OpeningContext.Document,
                        input.OpeningContext.Issue,
                        new ClashOpeningElement(input.LocalElements[0]),
                        new ClashOpeningElement(input.LinkedElements[0].Element, input.LinkedElements[0].Instance, input.LinkedElements[0].Transform),
                        input.OpeningContext.Settings,
                        input.OpeningContext.PhaseId,
                        preExtracted);
                    openingPreview = ClashOpeningTask.TryBuildPreview(previewRequest);
                }

                return new FocusGeometryResult(focusBox, overlay, openingPreview);
            }

            if (input.LocalElements.Count == 2)
            {
                Box3D? firstBox = ClashGeometryExtractor.TryGetHostBox(input.LocalElements[0]);
                Box3D? secondBox = ClashGeometryExtractor.TryGetHostBox(input.LocalElements[1]);
                if (firstBox is { } first && secondBox is { } second)
                {
                    ExtractedElementGeometry firstGeom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(input.LocalElements[0]);
                    extracted.Add(firstGeom);
                    ExtractedElementGeometry secondGeom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(input.LocalElements[1]);
                    extracted.Add(secondGeom);

                    (List<Solid> solids, Box3D? intersectionBox) = ClashGeometryExtractor.TryComputeSolidIntersections(firstGeom.Solids, secondGeom.Solids);
                    intersectionSolids.AddRange(solids);

                    Box3D focusBox = input.Mode == ClashFocusMode.ClashZone
                        ? ClashSectionBoxMath.ComputeFocusBox(first, second, intersectionBox, clashZoneMarginFeet, maxClearanceGapFeet)
                        : input.LocalBox.Expand(elementMarginFeet);
                    LogZone(input.Clash, input.Mode, first, second, intersectionBox, focusBox);
                    ClashOverlayGeometry? overlay = intersectionSolids.Count > 0
                        ? ClashGeometryExtractor.BuildOverlayGeometry([], [], null, intersectionSolids, focusBox)
                        : null;

                    ClashOpeningPreview? openingPreview = null;
                    if (ClashOpeningTask.IsOpeningPair(input.LocalElements[0], input.LocalElements[1]))
                    {
                        bool hasIntersection = intersectionSolids.Any(solid => Math.Abs(solid.Volume) > ClashOpeningGeometry.MinimumIntersectionVolume);
                        var preExtracted = new PreExtractedClashSolids(
                            input.LocalElements[0], firstGeom.Solids, firstGeom.Meshes.Count > 0,
                            input.LocalElements[1], secondGeom.Solids, secondGeom.Meshes.Count > 0,
                            hasIntersection);
                        var previewRequest = new OpeningPreviewRequest(
                            input.OpeningContext.Document,
                            input.OpeningContext.Issue,
                            new ClashOpeningElement(input.LocalElements[0]),
                            new ClashOpeningElement(input.LocalElements[1]),
                            input.OpeningContext.Settings,
                            input.OpeningContext.PhaseId,
                            preExtracted);
                        openingPreview = ClashOpeningTask.TryBuildPreview(previewRequest);
                    }

                    return new FocusGeometryResult(focusBox, overlay, openingPreview);
                }
            }

            // Without the second element the report's clash point stands in for it; over 2 m away it still falls back to the whole element.
            if (input.Mode == ClashFocusMode.ClashZone && input.ClashPoint is { } point)
            {
                Box3D focusBox = ClashSectionBoxMath.ComputeFocusBox(input.LocalBox, point, null, clashZoneMarginFeet, maxClearanceGapFeet);
                LogZone(input.Clash, input.Mode, input.LocalBox, point, null, focusBox);
                return new FocusGeometryResult(focusBox, null, null);
            }
            if (input.Mode == ClashFocusMode.ClashZone)
            {
                _logger.LogWarning("Clash {Clash}: clash zone has no second element with geometry (local={Local}, linked={Linked}), zoom stays on the whole element",
                    input.Clash, input.LocalElements.Count, input.LinkedElements.Count);
            }
            return new FocusGeometryResult(input.LocalBox.Expand(elementMarginFeet), null, null);
        }
        finally
        {
            foreach (Solid solid in intersectionSolids)
            {
                solid.Dispose();
            }
            foreach (ExtractedElementGeometry item in extracted)
            {
                item.Dispose();
            }
        }
    }

    // The NWC may be exported in shared or internal coordinates, so the candidate nearest the local element wins.
    // Shared comes first: it is Navisworks' default and wins the tie when a large element (a slab) contains several candidates.
    private static Box3D? ToInternalPoint(Document document, (double X, double Y, double Z)? meters, Box3D localBox)
    {
        if (meters is not { } p)
        {
            return null;
        }

        var raw = new XYZ(UnitManager.MmToFoot(p.X * 1000.0), UnitManager.MmToFoot(p.Y * 1000.0), UnitManager.MmToFoot(p.Z * 1000.0));
        // GetTotalTransform maps shared to internal coordinates (checked on Конфликт190: the point lands on the wall face).
        using Transform sharedToInternal = document.ActiveProjectLocation.GetTotalTransform();
        Box3D[] candidates = new[] { sharedToInternal.OfPoint(raw), raw }
            .Select(point => new Box3D(point.X, point.Y, point.Z, point.X, point.Y, point.Z))
            .ToArray();
        return candidates[ClashSectionBoxMath.PickClosestBoxIndex(localBox, candidates)];
    }

    private static void LogZone(string clash, ClashFocusMode mode, Box3D first, Box3D? second, Box3D? intersection, Box3D focus)
    {
        if (mode != ClashFocusMode.ClashZone)
        {
            return;
        }

        // ComputeFocusBox returns exactly this box when it found no solid intersection, box overlap or bridge within 2 m.
        bool wholeElement = focus == first.Expand(UnitManager.MmToFoot(ClashZoneMarginMm));
        _logger.Log(wholeElement ? LogLevel.Warning : LogLevel.Information,
            "Clash {Clash} zone{Fallback} (mm, X × Y × Z): solidIntersection={Intersection}, first={First}, second={Second}, focus={Focus}",
            clash, wholeElement ? " fell back to the whole first element" : "",
            ClashGeometryBounds.DescribeMm(intersection), ClashGeometryBounds.DescribeMm(first), ClashGeometryBounds.DescribeMm(second), ClashGeometryBounds.DescribeMm(focus));
    }

    // The view's own collector leaves out what Revit will not draw there: hidden elements, categories, filters, phases.
    private static void LogUndrawnElements(Document document, View3D view, string clash, IReadOnlyList<Element> elements)
    {
        if (elements.Count == 0)
        {
            return;
        }

        // Revit 2019 has no ElementIdSetFilter, so the view collector is narrowed by the elements' categories instead.
        List<ElementId> categoryIds = elements.Select(element => element.Category?.Id).OfType<ElementId>().Distinct().ToList();
        HashSet<ElementId> drawn = [];
        if (categoryIds.Count > 0)
        {
            using var categoryFilter = new ElementMulticategoryFilter(categoryIds);
            using var collector = new FilteredElementCollector(document, view.Id);
            drawn = [.. collector.WherePasses(categoryFilter).ToElementIds()];
        }
        ElementId phaseId = view.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId() ?? ElementId.InvalidElementId;
        foreach (Element element in elements.Where(element => !drawn.Contains(element.Id)))
        {
            string[] hidingFilters = view.GetFilters()
                .Where(filterId => !view.GetFilterVisibility(filterId) && filterId.ToElement<FilterElement>(document) switch
                {
                    ParameterFilterElement parameterFilter => parameterFilter.GetElementFilter()?.PassesFilter(element) == true,
                    SelectionFilterElement selectionFilter => selectionFilter.Contains(element.Id),
                    _ => false,
                })
                .Select(filterId => filterId.ToElement<FilterElement>(document)!.Name)
                .ToArray();
            _logger.LogWarning(
                "Clash {Clash}: element {Id} ({Category}) is not drawn on view {View}: hiddenElement={Hidden}, hiddenCategory={HiddenCategory}, phaseStatus={Phase}, hidingFilters={Filters}",
                clash, ElementIdHelper.GetRaw(element.Id), element.Category?.Name ?? "-", view.Name, element.IsHidden(view),
                element.Category is { } category && view.GetCategoryHidden(category.Id),
                phaseId == ElementId.InvalidElementId ? "-" : element.GetPhaseStatus(phaseId).ToString(),
                hidingFilters.Length == 0 ? "-" : string.Join(", ", hidingFilters));
        }
    }

    private void RestoreView(UIDocument uiDocument)
    {
        Document document = uiDocument.Document;
        if (_review.TryRestore(document, uiDocument.ActiveView.Id, Restore))
        {
            uiDocument.RefreshActiveView();
        }

        void Restore(ElementId previewViewId, ClashReviewSession<Document, ElementId>.OriginalView? original)
        {
            _overlayServer.ClearForDocument(document);
            ClearFocusedOverlay();
            if (original is not null)
            {
                if (ClashReviewView.FindReturnView(uiDocument, original.Id, previewViewId) is not { } originalView
                    || !ViewHelper.ActivateAndRefresh(uiDocument, originalView, _logger))
                {
                    throw new InvalidOperationException("The view active before clash review could not be opened.");
                }

                ElementId[] selection = original.Selection.Where(id => id.ToElement<Element>(document) is not null).ToArray();
                uiDocument.Selection.SetElementIds(selection);
            }

            ClashReviewView.CloseWindow(uiDocument, previewViewId);
        }
    }

    private static string Source(ClashElement item) => item.RevitPath ?? item.SourceModel ?? "unrecognized model";

    // Element IDs overlap between models of similar size, so one hit proves little: the link is kept only when
    // at least half of the report's IDs are model elements in it; otherwise a same-named wrong model is rolled back.
    private static bool TryAddLink(Document document, string path, IReadOnlyCollection<long> ids)
    {
        int found = 0;
        try
        {
            bool added = TransactionHelper.CreateTransaction(document, "Подключить связь для коллизии", () =>
            {
                using ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(path);
                using var options = new RevitLinkOptions(false);
                using LinkLoadResult result = RevitLinkType.Create(document, modelPath, options);
                if (!LinkLoadResult.IsCodeSuccess(result.LoadResult))
                {
                    throw new InvalidOperationException($"Could not load Revit link: {result.LoadResult}");
                }

                using RevitLinkInstance instance = RevitLinkInstance.Create(document, result.ElementId, ImportPlacement.Shared);
                if (instance.GetLinkDocument() is not { } linkedDocument)
                {
                    throw new InvalidOperationException("Revit link has no loaded document");
                }
                found = ids.Count(raw => ElementIdHelper.TryCreate(raw, out ElementId id)
                    && id.ToElement<Element>(linkedDocument) is { Category.CategoryType: CategoryType.Model } and not (ElementType or RevitLinkInstance));
                if (found * 2 < ids.Count)
                {
                    throw new InvalidOperationException($"Revit link has {found} of {ids.Count} report model element(s): {string.Join(", ", ids.Take(10))}");
                }
            }, rollbackOnError: true);
            if (added)
            {
                _logger.LogInformation("Clash link {Path} added: {Found} of {Count} report model element(s) found", path, found, ids.Count);
            }
            return added;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Could not add clash link {Path} for {Count} element(s)", path, ids.Count);
            return false;
        }
    }

    private static List<LoadedLink> GetLoadedLinks(Document document)
    {
        var result = new List<LoadedLink>();
        foreach (RevitLinkInstance instance in LinkHelper.GetLoadedLinkInstances(document))
        {
            Document linkDocument = instance.GetLinkDocument();
            string linkName = ClashReportReader.GetExportModelName(linkDocument.Title) ?? linkDocument.Title;
            string? centralPath = FilePathHelper.TryGetCentralModelPath(linkDocument, _logger);
            result.Add(new LoadedLink(instance, linkDocument, instance.GetTotalTransform(), linkName, linkDocument.PathName, centralPath));
        }

        return result;
    }

    private static void DisposeLoadedLinks(List<LoadedLink>? loadedLinks)
    {
        if (loadedLinks is null)
        {
            return;
        }

        foreach (LoadedLink link in loadedLinks)
        {
            link.Transform.Dispose();
        }
    }
}
