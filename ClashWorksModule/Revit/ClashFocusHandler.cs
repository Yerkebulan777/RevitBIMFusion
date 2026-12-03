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

internal sealed record ClashFocusRequest(Document Document, ClashIssue Issue, string ReportPath) : ClashViewRequest(Document);

internal sealed record ClashRestoreViewRequest(Document Document) : ClashViewRequest(Document);

internal sealed record ClashOpeningTaskRequest(Document Document, ClashIssue Issue) : ClashViewRequest(Document);

/// <summary>Loads or adds, after import, the links the report's clashes need, so the first zoom does not wait for them.</summary>
/// <remarks>Each group is one link model's report elements; a found file is added when it holds any of them.</remarks>
internal sealed record ClashLoadLinksRequest(Document Document, ClashElement[][] Links, string ReportPath, string Summary) : ClashViewRequest(Document);

internal sealed class ClashFocusHandler(
    Action<string> reportStatus,
    Action<ClashViewRequest, ClashElement[], string?[]> searchLinks) : IExternalEventHandler, IDisposable
{
    private sealed record LoadedLink(RevitLinkInstance Instance, Document Document, Transform Transform, string ModelName, string ModelPath, string? CentralPath);

    private sealed record LinkedClashElement(RevitLinkInstance Instance, Element Element, Transform Transform);

    private sealed record FocusGeometryResult(Box3D FocusBox, ClashOverlayGeometry? Overlay);

    private sealed record PreparedPreview(View3D View, ClashVisibilityResult Visibility, ClashOverlayGeometry? Overlay, ClashFocusMode Mode);

    private const double ElementMarginMm = 1000.0;
    private const double ClashZoneMarginMm = 300.0;
    private const double MaxClearanceGapMm = 2000.0;
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashFocusHandler>();
    private readonly ClashLinkOverlayServer _overlayServer = new();
    private readonly ClashReviewSession<Document, ElementId> _review = new();

    public ClashViewRequest? Request { get; set; }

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
        }
    }

    public void Dispose() => _overlayServer.Dispose();

    public void Execute(UIApplication application)
    {
        if (Request is not { } request)
        {
            return;
        }

        bool restoring = false;
        try
        {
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
                if (request is ClashFocusRequest or ClashOpeningTaskRequest)
                {
                    reportStatus("Откройте модель, для которой загружен этот отчёт.");
                }
                return;
            }

            if (request is ClashFocusRequest focusRequest)
            {
                reportStatus(Focus(uiDocument, focusRequest.Issue, focusRequest: focusRequest));
            }
            else if (request is ClashOpeningTaskRequest opening)
            {
                reportStatus(Focus(uiDocument, opening.Issue, application.MainWindowHandle));
            }
            else if (request is ClashLoadLinksRequest links)
            {
                LoadReportLinks(links);
            }
        }
        catch (ClashOpeningException ex)
        {
            reportStatus(ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "ClashWorks failed to execute {RequestType}", request.GetType().Name);
            reportStatus(restoring
                ? "Коллизия отмечена решённой. Не удалось завершить восстановление вида. Подробности см. в журнале надстройки."
                : request is ClashOpeningTaskRequest
                    ? "Не удалось создать задание на отверстие. Подробности см. в журнале надстройки."
                    : "Не удалось показать коллизию. Подробности см. в журнале надстройки.");
        }
        finally
        {
            Request = null;
        }
    }

    // Pass 1 loads Manage Links entries and hands links absent from the project to the disk search;
    // pass 2 (LinkFiles set) adds each link found exactly once, then reports only what is still missing.
    private void LoadReportLinks(ClashLoadLinksRequest request)
    {
        Document document = request.Document;
        if (document.IsReadOnly)
        {
            return;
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
            reportStatus($"{summary}\nПоиск файлов связей в папках отчёта и проекта: {notInProject.Length}…");
            return;
        }

        var reasons = new Dictionary<ClashElement, string>();
        int added = 0;
        foreach (var (item, group, _) in notInProject)
        {
            string[] candidates = request.LinkFiles!.TryGetValue(item, out string[]? files) ? files : [];
            // All the link's report elements vote, so one deleted element does not reject the whole link.
            if (candidates.Length == 1 && TryAddLink(document, candidates[0], group.Select(element => element.Id).ToArray()))
            {
                added++;
                continue;
            }
            reasons[item] = candidates.Length switch
            {
                0 => $"{Source(item)} (файл не найден в папках отчёта и проекта)",
                1 => $"{Source(item)} (не удалось подключить {candidates[0]} — в модели нет и половины из {group.Length} элементов отчёта: другая модель или устаревший отчёт)",
                _ => $"{Source(item)} (найдено несколько файлов, подключите нужный вручную: {string.Join(", ", candidates)})",
            };
        }

        // "Found" uses zoom's rule (a placed loaded instance), so a loaded but unplaced link is reported too.
        List<LoadedLink> placed = GetLoadedLinks(document);
        ClashElement[] missing;
        try
        {
            missing = checks
                .Where(pair => !placed.Any(link => pair.Item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath)))
                .Select(pair => pair.Item)
                .ToArray();
        }
        finally
        {
            DisposeLoadedLinks(placed);
        }
        // The user sees only file names; the reason for each stays in the log.
        foreach (var (item, _, check) in checks.Where(pair => missing.Contains(pair.Item)))
        {
            _logger.LogWarning("Report link not added: {Reason}", reasons.TryGetValue(item, out string? reason) ? reason : DescribeMissingLink(item, check));
        }
        _logger.LogInformation("Report links checked: {Count}, loaded now: {Loaded}, added: {Added}, missing: {Missing}",
            checks.Length, loaded, added, missing.Length);

        string[] names = missing.Select(LinkFileName).ToArray();
        string status = summary + (added > 0 ? $"\nСвязи подключены автоматически: {added}" : "");
        if (names.Length > 0)
        {
            status += $"\nНе найдены связи: {string.Join(", ", names)}";
        }
        reportStatus(status);
        if (names.Length > 0)
        {
            TaskDialog.Show("ClashWorks", $"Не найдены связи:\n\n{string.Join("\n", names)}");
        }
    }

    private static string LinkFileName(ClashElement item) =>
        item.RevitPath is { } path ? Path.GetFileName(path) : item.SourceModel ?? Source(item);

    private static string?[] GetAnchorPaths(string reportPath, string modelPath, string? centralPath, IEnumerable<LoadedLink> links) =>
        new[] { reportPath, centralPath, modelPath }
            .Concat(links.SelectMany(link => new[] { link.CentralPath, link.ModelPath }))
            .ToArray();

    internal static (string ModelName, string ModelPath, string? CentralPath) GetProjectKey(Document document) => (
        ClashReportReader.GetExportModelName(document.Title) ?? document.Title,
        document.PathName,
        FilePathHelper.TryGetCentralModelPath(document, _logger));

    private string Focus(UIDocument uiDocument, ClashIssue issue, IntPtr? openingDialogOwner = null, ClashFocusRequest? focusRequest = null)
    {
        Document document = uiDocument.Document;
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            _logger.LogWarning("Clash {Clash}: document {Model} is read-only or a family", issue.Name, document.Title);
            return openingDialogOwner is null
                ? "Для перехода к коллизии нужен редактируемый проект Revit."
                : "Для создания задания нужен редактируемый проект Revit.";
        }

        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        var localElements = new List<Element>();
        var linkedGroups = new List<List<LinkedClashElement>>();
        var matchedLinkInstances = new List<RevitLinkInstance>();
        var skipped = new List<string>();
        var missingLinks = new List<ClashElement>();
        int missingInLoadedLinkCount = 0;
        List<LoadedLink>? loadedLinks = null;
        try
        {
            CollectElements();
            // Each missing link is checked against Manage Links and the disk; listed but unloaded links are loaded here.
            Dictionary<string, LinkFileCheck> linkChecks = missingLinks.ToDictionary(
                Source, item => LinkHelper.EnsureLinkLoaded(document, item.RevitPath, item.SourceModel, _logger, issue.Name));
            int autoLoaded = linkChecks.Values.Count(check => check.Status == LinkFileStatus.LoadedNow);
            string? addedLinkPath = null;
            if (focusRequest is not null && localElements.Count > 0 && missingLinks.Count == 1
                && linkChecks[Source(missingLinks[0])].Status == LinkFileStatus.NotInProject)
            {
                ClashElement missing = missingLinks[0];
                if (focusRequest.LinkFiles is not { } found)
                {
                    searchLinks(focusRequest, [missing], GetAnchorPaths(focusRequest.ReportPath, modelPath, centralPath, loadedLinks ?? []));
                    return $"Поиск файла связи {LinkFileName(missing)}…";
                }
                // A link that cannot be added is logged and the local element is still zoomed to below.
                string[] candidates = found.TryGetValue(missing, out string[]? files) ? files : [];
                if (candidates.Length == 1 && TryAddLink(document, candidates[0], [missing.Id]))
                {
                    addedLinkPath = candidates[0];
                    linkChecks[Source(missing)] = new LinkFileCheck(LinkFileStatus.LoadedNow, addedLinkPath);
                }
                else
                {
                    _logger.LogWarning("Clash {Clash}: link {Source} not added, {Count} file(s) found: {Files}",
                        issue.Name, Source(missing), candidates.Length, string.Join("; ", candidates));
                }
            }

            if (autoLoaded > 0 || addedLinkPath is not null)
            {
                // A freshly loaded link turns missing elements into linked ones, so collect again.
                localElements.Clear();
                linkedGroups.Clear();
                matchedLinkInstances.Clear();
                skipped.Clear();
                missingLinks.Clear();
                missingInLoadedLinkCount = 0;
                DisposeLoadedLinks(loadedLinks);
                loadedLinks = null;
                CollectElements();
            }
            _logger.LogDebug(
                "Clash {Clash} in {Model}: local={Local}, linkedGroups={Linked}, skipped={Skipped}, missingLinks={Missing}, loadedLinks={LoadedLinks}",
                issue.Name, modelName, localElements.Count, linkedGroups.Count, skipped.Count, missingLinks.Count, loadedLinks?.Count ?? 0);

            // A missing link still allows the element zoom; only the opening task needs both elements.
            string? missingLinkNames = null;
            int missingLinkItems = 0;
            if (missingLinks.Count > 0)
            {
                // Loaded paths show at once whether the link is really missing or only has a different path than the report.
                _logger.LogWarning("Clash {Clash} in {Model}: links not loaded: {Links}; loaded links: {LoadedPaths}",
                    issue.Name, modelName, string.Join("; ", missingLinks.Select(item =>
                        DescribeMissingLink(item, linkChecks.TryGetValue(Source(item), out LinkFileCheck check) ? check : default))),
                    string.Join(", ", (loadedLinks ?? []).Select(link => link.ModelPath)));
                missingLinkNames = string.Join(", ", missingLinks.Select(LinkFileName));
                if (openingDialogOwner is not null || localElements.Count == 0)
                {
                    return $"Не найдена связь: {missingLinkNames}. Коллизия {issue.Name} не показана.";
                }
                missingLinkItems = new[] { issue.FirstElement, issue.SecondElement }
                    .Count(item => item is not null && missingLinks.Any(link => Source(link) == Source(item)));
            }

            Box3D? localBox = CombineHostBoxes(localElements, skipped);
            if (skipped.Count > 0)
            {
                string reasons = string.Join(", ", skipped);
                _logger.LogWarning("Clash {Clash} in {Model} has skipped items: {Reasons}", issue.Name, modelName, reasons);
            }
            if (localBox is not { } localBounds)
            {
                _logger.LogWarning("Clash {Clash} in {Model}: no element with geometry in the active project (touchesProject={Touches})",
                    issue.Name, modelName, issue.TouchesProject(modelName, modelPath, centralPath));
                // A local element that is gone (often deleted as the fix) must not read as "another model".
                if (issue.TouchesProject(modelName, modelPath, centralPath))
                {
                    return "В активном проекте не найдены элементы коллизии с геометрией.";
                }
                string[] sources = new[] { issue.FirstElement, issue.SecondElement }
                    .Select(item => item?.RevitPath ?? item?.SourceModel)
                    .OfType<string>()
                    .Distinct()
                    .ToArray();
                return sources.Length == 0
                    ? "В активном проекте не найдены элементы коллизии с геометрией."
                    : $"Коллизия {issue.Name} относится к другой модели: {string.Join(", ", sources)}. Откройте её или загрузите как связь.";
            }

            if (openingDialogOwner is { } owner)
            {
                if (localElements.Count + linkedGroups.Count != 2 || linkedGroups.Any(group => group.Count != 1))
                {
                    return "Для задания нужны два однозначно найденных элемента. Проверьте элементы и экземпляры связей.";
                }

                ClashOpeningElement[] pair = localElements.Select(element => new ClashOpeningElement(element))
                    .Concat(linkedGroups.Select(group => new ClashOpeningElement(group[0].Element, group[0].Instance, group[0].Transform)))
                    .ToArray();
                return ClashOpeningTask.Run(uiDocument, owner, pair[0], pair[1]);
            }

            List<LinkedClashElement> linkedElements = SelectBestLinkedElements(linkedGroups, localBounds);
            RevitLinkInstance[] visibleLinks = linkedElements.Count > 0
                ? linkedElements.Select(item => item.Instance).Distinct().ToArray()
                : matchedLinkInstances.Distinct().ToArray();
            Element[] linkedElementList = linkedElements.Select(item => item.Element).ToArray();
            Box3D? clashPoint = ToInternalPoint(document, issue.PointMeters, localBounds);
            using var sectionBox = new BoundingBoxXYZ();

            return _review.Show<PreparedPreview>(document, uiDocument.ActiveView.Id, issue,
                () => uiDocument.Selection.GetElementIds().ToArray(), Prepare, Show);

            (ElementId ViewId, PreparedPreview Preview) Prepare(ClashReviewSession<Document, ElementId>.FocusPlan plan)
            {
                FocusGeometryResult geometry = ComputeFocusGeometry(issue.Name, localElements, linkedElements, localBounds, clashPoint, plan.Mode);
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

                    ClashVisibilityResult ensuredVisibility = ClashViewVisibility.EnsureVisible(issue.Name, document, target, localElements, visibleLinks, linkedElementList);
                    ClashElementColorizer.Apply(document, target, localElements);
                    return (target, ensuredVisibility);
                });
                return (view.Id, new PreparedPreview(view, visibility, geometry.Overlay, plan.Mode));
            }

            (bool Zoomed, string Message) Show(PreparedPreview preview)
            {
                ClashVisibilityResult visibility = preview.Visibility;
                if (preview.Overlay is not null)
                {
                    _overlayServer.SetScene(document, preview.View.Id, preview.Overlay);
                }
                else
                {
                    _overlayServer.Clear();
                }

                // Zoom only after the view window is current and repainted; a zoom issued while it is still opening is lost.
                if (!ViewHelper.ActivateAndRefresh(uiDocument, preview.View, _logger))
                {
                    _overlayServer.Clear();
                    return (false, "Не удалось открыть вид коллизии. Подробности см. в журнале надстройки.");
                }
                ElementId[] ids = localElements.Select(element => element.Id).ToArray();
                uiDocument.Selection.SetElementIds(ids);
                bool zoomed = ViewHelper.ZoomToBox(uiDocument, preview.View, sectionBox);
                if (!zoomed)
                {
                    _logger.LogWarning("Clash {Clash}: no open window for view {View}, zoom skipped", issue.Name, preview.View.Name);
                }
                uiDocument.UpdateAllOpenViews();
                uiDocument.RefreshActiveView();
                LogUndrawnElements(document, preview.View, issue.Name, localElements);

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
                if (missingInLoadedLinkCount > 0)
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
                if (missingLinkNames is not null)
                {
                    summary += $" · не найдена связь: {missingLinkNames}";
                }
                _logger.LogInformation("Clash {Clash} shown in {Model}: mode={Mode}, local={Local}, linked={Linked}, overlayTriangles={Triangles}, zoomed={Zoomed}, skipped={Skipped}",
                    issue.Name, modelName, preview.Mode, ids.Length, linkedElements.Count, preview.Overlay?.Triangles.Count ?? 0, zoomed, skipped.Count);
                if (skipped.Count > missingInLoadedLinkCount + missingLinkItems)
                {
                    summary += " · часть коллизии недоступна в активной модели";
                }
                return (zoomed, summary);
            }
        }
        finally
        {
            DisposeLoadedLinks(loadedLinks);
        }

        void CollectElements()
        {
            AddElement(issue.FirstElement, itemNumber: 1);
            AddElement(issue.SecondElement, itemNumber: 2);
        }

        void AddElement(ClashElement? item, int itemNumber)
        {
            if (item is null)
            {
                skipped.Add($"item {itemNumber} has no Revit ID");
                return;
            }
            if (!ElementIdHelper.TryCreate(item.Id, out ElementId id))
            {
                skipped.Add($"item {itemNumber} ID {item.Id} is out of range");
                return;
            }
            if (item.MatchesProject(modelName, modelPath, centralPath))
            {
                Element? element = id.ToElement<Element>(document);
                if (element is null or RevitLinkInstance or ElementType)
                {
                    skipped.Add($"item {itemNumber} ID {item.Id} is not a local element instance (found {element?.GetType().Name ?? "nothing"})");
                }
                else if (!localElements.Any(existing => existing.Id == id))
                {
                    localElements.Add(element);
                }
                return;
            }

            loadedLinks ??= GetLoadedLinks(document);
            bool linkLoaded = false;
            var candidates = new List<LinkedClashElement>();
            var misses = new List<string>();
            foreach (LoadedLink link in loadedLinks)
            {
                if (!item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath))
                {
                    continue;
                }

                linkLoaded = true;
                matchedLinkInstances.Add(link.Instance);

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
                linkedGroups.Add(candidates);
                return;
            }

            string source = Source(item);
            skipped.Add(linkLoaded
                ? $"item {itemNumber} ID {item.Id} not found in loaded {source} ({string.Join("; ", misses)})"
                : $"item {itemNumber} ID {item.Id} is from {source}");
            if (linkLoaded)
            {
                missingInLoadedLinkCount++;
            }
            // A loaded link that lacks the element is a deleted element, not a missing link.
            if (!linkLoaded && (item.RevitPath is not null || item.SourceModel is not null) && !missingLinks.Any(missing => Source(missing) == source))
            {
                missingLinks.Add(item);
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

    private static FocusGeometryResult ComputeFocusGeometry(string clash, IReadOnlyList<Element> localElements, IReadOnlyList<LinkedClashElement> linkedElements, Box3D localBox, Box3D? clashPoint, ClashFocusMode mode)
    {
        double elementMarginFeet = UnitManager.MmToFoot(ElementMarginMm);
        double clashZoneMarginFeet = UnitManager.MmToFoot(ClashZoneMarginMm);
        double maxClearanceGapFeet = UnitManager.MmToFoot(MaxClearanceGapMm);

        var extracted = new List<ExtractedElementGeometry>();
        var intersectionSolids = new List<Solid>();

        try
        {
            if (linkedElements.Count > 0)
            {
                Box3D? linkedBox = null;
                var linkedSolids = new List<Solid>();
                var linkedMeshes = new List<(Mesh Mesh, Transform? Transform)>();

                foreach (LinkedClashElement linked in linkedElements)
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
                foreach (Element localElement in localElements)
                {
                    ExtractedElementGeometry geom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(localElement);
                    extracted.Add(geom);
                    localSolids.AddRange(geom.Solids);
                }

                (List<Solid> solids, Box3D? intersectionBox) = ClashGeometryExtractor.TryComputeSolidIntersections(localSolids, linkedSolids);
                intersectionSolids.AddRange(solids);

                Box3D focusBox = mode == ClashFocusMode.ClashZone
                    ? ClashSectionBoxMath.ComputeFocusBox(localBox, linkedBox, intersectionBox, clashZoneMarginFeet, maxClearanceGapFeet)
                    : localBox.Expand(elementMarginFeet);
                LogZone(clash, mode, localBox, linkedBox, intersectionBox, focusBox);
                ClashOverlayGeometry? overlay = ClashGeometryExtractor.BuildOverlayGeometry(linkedSolids, linkedMeshes, linkedBox, intersectionSolids, focusBox);
                return new FocusGeometryResult(focusBox, overlay);
            }

            if (localElements.Count == 2)
            {
                Box3D? firstBox = ClashGeometryExtractor.TryGetHostBox(localElements[0]);
                Box3D? secondBox = ClashGeometryExtractor.TryGetHostBox(localElements[1]);
                if (firstBox is { } first && secondBox is { } second)
                {
                    ExtractedElementGeometry firstGeom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(localElements[0]);
                    extracted.Add(firstGeom);
                    ExtractedElementGeometry secondGeom = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(localElements[1]);
                    extracted.Add(secondGeom);

                    (List<Solid> solids, Box3D? intersectionBox) = ClashGeometryExtractor.TryComputeSolidIntersections(firstGeom.Solids, secondGeom.Solids);
                    intersectionSolids.AddRange(solids);

                    Box3D focusBox = mode == ClashFocusMode.ClashZone
                        ? ClashSectionBoxMath.ComputeFocusBox(first, second, intersectionBox, clashZoneMarginFeet, maxClearanceGapFeet)
                        : localBox.Expand(elementMarginFeet);
                    LogZone(clash, mode, first, second, intersectionBox, focusBox);
                    ClashOverlayGeometry? overlay = intersectionSolids.Count > 0
                        ? ClashGeometryExtractor.BuildOverlayGeometry([], [], null, intersectionSolids, focusBox)
                        : null;
                    return new FocusGeometryResult(focusBox, overlay);
                }
            }

            // Without the second element the report's clash point stands in for it; over 2 m away it still falls back to the whole element.
            if (mode == ClashFocusMode.ClashZone && clashPoint is { } point)
            {
                Box3D focusBox = ClashSectionBoxMath.ComputeFocusBox(localBox, point, null, clashZoneMarginFeet, maxClearanceGapFeet);
                LogZone(clash, mode, localBox, point, null, focusBox);
                return new FocusGeometryResult(focusBox, null);
            }
            if (mode == ClashFocusMode.ClashZone)
            {
                _logger.LogWarning("Clash {Clash}: clash zone has no second element with geometry (local={Local}, linked={Linked}), zoom stays on the whole element",
                    clash, localElements.Count, linkedElements.Count);
            }
            return new FocusGeometryResult(localBox.Expand(elementMarginFeet), null);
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
            clash, wholeElement ? " fell back to the whole first element" : "", Mm(intersection), Mm(first), Mm(second), Mm(focus));

        static string Mm(Box3D? box) => box is { } b
            ? FormattableString.Invariant($"{UnitManager.FootToWholeMm(b.MinX)}..{UnitManager.FootToWholeMm(b.MaxX)} × {UnitManager.FootToWholeMm(b.MinY)}..{UnitManager.FootToWholeMm(b.MaxY)} × {UnitManager.FootToWholeMm(b.MinZ)}..{UnitManager.FootToWholeMm(b.MaxZ)}")
            : "none";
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

    // Tells the user which step fixes the link: re-export, add, reload or point Manage Links at the report's path.
    private static string DescribeMissingLink(ClashElement item, LinkFileCheck check)
    {
        string source = Source(item);
        string? reason = check.Status switch
        {
            LinkFileStatus.FileNotFound => "файл по этому пути не найден — проверьте путь или переэкспортируйте отчёт",
            LinkFileStatus.PathMismatch => $"в диспетчере связей эта связь подключена по другому пути: {check.LinkPath}",
            LinkFileStatus.NotInProject => item.RevitPath is null
                ? "связи с таким именем нет в диспетчере связей"
                : "файл найден, но связи нет в диспетчере связей — добавьте её",
            LinkFileStatus.LoadFailed => "связь есть в диспетчере связей, но Revit не смог её загрузить",
            LinkFileStatus.Loaded or LinkFileStatus.LoadedNow => "связь загружена, но не размещена в проекте — вставьте её через «Связать модель Revit» или проверьте путь",
            _ => null,
        };
        return reason is null ? source : $"{source} ({reason})";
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
