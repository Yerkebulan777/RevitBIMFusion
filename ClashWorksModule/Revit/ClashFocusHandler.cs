using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.DB.Plumbing;
using ClashWorksModule.Core;
using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;
using Path = System.IO.Path;

namespace ClashWorksModule.Revit;

internal abstract record ClashViewRequest(Document Document)
{
    /// <summary>RVT files found on disk for links missing from Manage Links; null until the background search has run.</summary>
    internal IReadOnlyDictionary<ClashElement, string[]>? LinkFiles { get; init; }
}

internal sealed record ClashFocusRequest(Document Document, ClashIssue Issue, string ReportPath, ClashOpeningSettings OpeningSettings) : ClashViewRequest(Document)
{
    public long[] ResolvedNeighbourIds { get; init; } = [];
}

internal sealed record ClashClearHighlightRequest(Document Document) : ClashViewRequest(Document);
internal sealed record ClashResolveRequest(Document Document, ClashIssue Issue) : ClashViewRequest(Document);

internal sealed record ClashOpeningPreviewRequest(Document Document, ClashIssue Issue, ClashOpeningSettings OpeningSettings) : ClashViewRequest(Document);

internal sealed record ClashOpeningExecuteRequest(Document Document, IReadOnlyList<ClashIssue> Issues, ClashOpeningSettings OpeningSettings)
    : ClashViewRequest(Document)
{
    /// <summary>The button promised only the report entry, for a task or opening that was in place when it was pressed.</summary>
    public bool ResolveOnly { get; init; }
}

internal sealed record ClashAutoFixStepRequest(
    Document Document,
    ClashIssue Issue,
    ClashOpeningSettings OpeningSettings,
    bool IsFirstStep,
    ClashWallGroupSettings? WallGroupSettings = null,
    Func<bool>? IsCancelled = null)
    : ClashViewRequest(Document);

internal sealed record ClashRefreshViewRequest(Document Document) : ClashViewRequest(Document);
internal sealed record ClashApplyIsolationRequest(Document Document) : ClashViewRequest(Document);
internal sealed record ClashApplyHighlightRequest(Document Document) : ClashViewRequest(Document);

internal sealed record ClashHandlerUpdate(string? StatusMessage, ClashOpeningPreview? OpeningPreview, bool UpdateOpeningPreview, ClashIssue? ResolveIssue = null)
{
    /// <summary>Links were loaded, so the list must be grouped and merged again.</summary>
    public bool RegroupList { get; init; }

    /// <summary>Links confirmed missing or unplaced; null when this update did not check links.</summary>
    public ClashElement[]? MissingLinks { get; init; }

    /// <summary>True when <see cref="MissingLinks"/> replaces the report's full missing-link state.</summary>
    public bool ReplaceMissingLinks { get; init; }

    /// <summary>Severity of <see cref="StatusMessage"/> for UI display.</summary>
    public ClashMessageSeverity Severity { get; init; }

    /// <summary>Result of one batch auto-fix step; null for all other requests.</summary>
    public ClashAutoFixStepResult? AutoFixStep { get; init; }

    /// <summary>Summary of a link load that did not run because another model was active.</summary>
    public string? DeferredLinksSummary { get; init; }
}

/// <summary>Loads or adds, after import, the links the report's clashes need, so the first zoom does not wait for them.</summary>
/// <remarks>Each group is one link model's report elements; a found file is added when it holds any of them.</remarks>
internal sealed record ClashLoadLinksRequest(Document Document, ClashElement[][] Links, string ReportPath, string Summary) : ClashViewRequest(Document);

internal sealed class ClashFocusHandler(
    Action<ClashHandlerUpdate> reportUpdate,
    Action<ClashViewRequest, ClashElement[], string?[]> searchLinks) : IExternalEventHandler, IDisposable
{
    private sealed record LoadedLink(RevitLinkInstance Instance, Document Document, Transform Transform, string ModelName, string ModelPath, string? CentralPath, string? TypeName);



    private sealed record PreparedPreview(View3D View, ClashVisibilityResult Visibility, ClashOverlayGeometry? Overlay,
        ClashOpeningPreview? OpeningPreview, ClashFocusMode Mode, ClashElementColors Colors, ClashIsolationScope Isolation, bool Isolated);



    private sealed class CollectedClashElements : IDisposable
    {
        public List<Element> LocalElements { get; } = [];
        public List<List<LinkedClashElement>> LinkedGroups { get; } = [];
        public List<RevitLinkInstance> MatchedLinkInstances { get; } = [];
        public List<string> Skipped { get; } = [];
        // Skipped goes to the log; Problems says the same to the user.
        public List<string> Problems { get; } = [];
        // Never cleared: a placement over several clashes reports every substitute, a second collection adds no copy.
        public HashSet<string> Replacements { get; } = [];
        public bool Substituted => Replacements.Count > 0;
        public string WithReplacements(string message) => string.Join(" ", new[] { message }.Concat(Replacements));
        // Off for the resolution check: a deleted element must stay deleted there.
        public bool AllowSubstitute { get; init; } = true;
        public List<ClashElement> MissingLinks { get; } = [];
        public int MissingInLoadedLinkCount { get; set; }
        public PointSearch? SearchAtPoint { get; set; }
        public ClashPointGeometry? PointGeometry { get; set; }
        public bool ResolvedFromType { get; set; }
        public bool? AllLayersClear { get; set; }
        public bool HasDeletedLinkedElement { get; set; }
        public int MissingLinkItemCount { get; set; }
        public List<LoadedLink>? LoadedLinks { get; set; }

        public void ClearIssueResults()
        {
            LocalElements.Clear();
            LinkedGroups.Clear();
            MatchedLinkInstances.Clear();
            Skipped.Clear();
            Problems.Clear();
            MissingLinks.Clear();
            MissingInLoadedLinkCount = 0;
            SearchAtPoint = null;
            ResolvedFromType = false;
            AllLayersClear = null;
            HasDeletedLinkedElement = false;
            MissingLinkItemCount = 0;
        }

        // The links are read again by the next collection; nothing of the previous one is left to use their transforms.
        public void Reset()
        {
            ClearIssueResults();
            ReleaseGeometry();
        }

        public void Dispose() => ReleaseGeometry();

        private void ReleaseGeometry()
        {
            PointGeometry?.Dispose();
            PointGeometry = null;
            DisposeLoadedLinks(LoadedLinks);
            LoadedLinks = null;
        }
    }

    private static readonly ILogger _logger = LoggerFactory.CreateLogger<ClashFocusHandler>();
    private static readonly double PointModelSearchRadiusFeet = UnitManager.MmToFoot(5000.0);
    private readonly ClashLinkOverlayServer _overlayServer = new();
    private readonly ClashReviewSession<Document, ElementId> _review = new();
    // Links whose disk search or add already failed for this report: repeat zooms skip the search and the RVT load.
    private readonly HashSet<string> _unresolvedLinks = new(StringComparer.OrdinalIgnoreCase);
    private Document? _lastFocusedDocument;
    private ElementId? _lastFocusedViewId;
    private ClashFocusRequest? _lastFocus;
    private ClashOverlayGeometry? _lastBaseOverlay;
    private OverlaySegment[]? _lastPreviewSegments;
    // The current zoom can be recolored or isolated without measuring it again.
    private (Document Document, ElementId ViewId, ClashElementColors Colors, ClashIsolationScope Isolation, bool Isolated)? _lastShown;

    public ClashViewRequest? Request { get; set; }

    public bool IsolateClash { get; set; }
    public bool HighlightClash { get; set; } = true;

    public bool CanSupersedePendingRequest => Request is ClashOpeningPreviewRequest;

    public string GetName() => "RevitBIMFusion.ClashWorks";

    public bool HasPendingClear(Document document) => _review.HasPendingClear(document);

    public bool CanResolve(Document document, ClashIssue issue) => document.IsValidObject && _review.CanResolve(document, issue);

    public bool WasZoneZoomed(Document document, ClashIssue issue) => document.IsValidObject && _review.WasZoneZoomed(document, issue);

    public bool TryResolve(Document document, ClashIssue issue, Func<bool> save) =>
        document.IsValidObject && _review.TryResolve(document, issue, save);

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

    // Called from Idling after the window closed: without the overlay the view must not stay isolated.
    public void Dispose()
    {
        LiftIsolation();
        _overlayServer.Dispose();
    }

    public void Execute(UIApplication application)
    {
        if (Request is not { } request)
        {
            return;
        }

        ClashHandlerUpdate? pendingUpdate = null;
        bool showMissingLinksDialog = false;
        string[] missingLinkNames = [];
        try
        {
            // Every request logs to Documents\RevitBIMFusion\Logs\CLASH, reopened when another command took the shared logger.
            _ = ClashLog.Activate(request.Document is { IsValidObject: true } loggedDocument ? loggedDocument.Title : "");

            UIDocument? uiDocument = ActiveDocumentHelper.GetActiveDocumentOrNull(application);
            if (uiDocument is not null)
            {
                ClearResolvedHighlight(uiDocument);
            }

            if (uiDocument is null || !request.Document.IsValidObject || !uiDocument.Document.Equals(request.Document))
            {
                if (request is ClashFocusRequest focus)
                {
                    _logger.LogWarning("Clash {Clash}: the active document is not the one the report was loaded for", focus.Issue.Name);
                }
                if (request is ClashOpeningPreviewRequest)
                {
                    pendingUpdate = new ClashHandlerUpdate("Откройте модель отчёта.", null, true) { Severity = ClashMessageSeverity.Warning };
                }
                else if (request is ClashAutoFixStepRequest autoFixStep)
                {
                    pendingUpdate = new ClashHandlerUpdate("Откройте модель отчёта.", null, false)
                    {
                        Severity = ClashMessageSeverity.Warning,
                        AutoFixStep = new ClashAutoFixStepResult(autoFixStep.Issue, ClashFixOutcome.Skipped, "Откройте модель отчёта.", Aborted: true),
                    };
                }
                else if (request is ClashLoadLinksRequest deferred)
                {
                    pendingUpdate = new ClashHandlerUpdate(null, null, false) { DeferredLinksSummary = deferred.Summary };
                }
                else if (request is ClashFocusRequest or ClashOpeningExecuteRequest or ClashResolveRequest or ClashApplyIsolationRequest or ClashApplyHighlightRequest)
                {
                    pendingUpdate = new ClashHandlerUpdate("Откройте модель отчёта.", null, false) { Severity = ClashMessageSeverity.Warning };
                }
            }
            else
            {
                // Outside every transaction below: Revit opens the bundled family file to read the types the first preview offers.
                if (request is ClashFocusRequest or ClashOpeningPreviewRequest or ClashOpeningExecuteRequest or ClashAutoFixStepRequest)
                {
                    ClashOpeningFamilies.ReadTypeNames(uiDocument.Document, ClashOpeningTask.TaskFamilyName);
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
                else if (request is ClashAutoFixStepRequest autoFixRequest)
                {
                    pendingUpdate = HandleAutoFixStep(uiDocument, autoFixRequest);
                }
                else if (request is ClashRefreshViewRequest)
                {
                    uiDocument.RefreshActiveView();
                    pendingUpdate = new ClashHandlerUpdate(null, null, false);
                }
                else if (request is ClashApplyIsolationRequest or ClashApplyHighlightRequest)
                {
                    pendingUpdate = ApplyViewOptions(uiDocument, request is ClashApplyHighlightRequest);
                }
                else if (request is ClashResolveRequest resolveRequest)
                {
                    pendingUpdate = CheckResolution(uiDocument, resolveRequest);
                }
                else if (request is ClashClearHighlightRequest)
                {
                    // Cleared above; the empty update lets the window retry the preview that waited behind this request.
                    pendingUpdate = new ClashHandlerUpdate(null, null, false);
                }
                else if (request is ClashLoadLinksRequest links)
                {
                    (pendingUpdate, missingLinkNames) = LoadReportLinks(uiDocument, links);
                    showMissingLinksDialog = missingLinkNames.Length > 0;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            bool rejected = ex is ClashOpeningException;
            if (rejected)
            {
                // The panel shows the message; this is the only line written for the rejection, with what explains it.
                string details = ex is ClashOpeningException { Details: { } value } ? $" ({value})" : "";
                _logger.LogWarning(ex, "ClashWorks {RequestType} rejected: {Message}{Details}", request.GetType().Name, ex.Message, details);
            }
            else
            {
                _logger.LogError(ex, "ClashWorks failed to execute {RequestType}", request.GetType().Name);
            }
            string message = rejected ? ex.Message : request switch
            {
                ClashOpeningExecuteRequest => "Не исправлено. См. журнал.",
                ClashAutoFixStepRequest => "Автоисправление не удалось. См. журнал.",
                ClashResolveRequest => "Пересечение не проверено. См. журнал.",
                _ => "Коллизия не показана. См. журнал.",
            };
            if (request is ClashFocusRequest)
            {
                InvalidateFocus(request.Document);
            }
            bool resetPreview = request is ClashFocusRequest or ClashOpeningPreviewRequest or ClashOpeningExecuteRequest or ClashResolveRequest;
            pendingUpdate = new ClashHandlerUpdate(message, null, resetPreview)
            {
                Severity = ClashMessageSeverity.Error,
                AutoFixStep = request is ClashAutoFixStepRequest failedStep
                    ? new ClashAutoFixStepResult(failedStep.Issue, ClashFixOutcome.Failed, message)
                    : null,
            };
        }
        finally
        {
            Request = null;
        }

        if (pendingUpdate is not null)
        {
            if (pendingUpdate.UpdateOpeningPreview && request.Document.IsValidObject)
            {
                ClashIssue? verified = pendingUpdate.OpeningPreview is { AllLayersClear: true } clear ? clear.Issue : null;
                _review.SetClearIssue(request.Document, verified);
            }
            reportUpdate(pendingUpdate);
        }
        if (showMissingLinksDialog)
        {
            TaskDialog.Show("ClashWorks", $"Не найдены связи:\n\n{string.Join("\n", missingLinkNames)}");
        }
    }

    // Pass 1 loads Manage Links entries and hands links absent from the project to the disk search;
    // pass 2 (LinkFiles set) adds each link found exactly once, then reports only what is still missing.
    private (ClashHandlerUpdate? Update, string[] MissingNames) LoadReportLinks(UIDocument uiDocument, ClashLoadLinksRequest request)
    {
        Document document = request.Document;
        if (document.IsReadOnly)
        {
            return (null, []);
        }

        string[] reportPaths = request.Links.Select(group => group[0].RevitPath).OfType<string>().ToArray();
        int removed = 0;
        int madeAbsolute = 0;
        if (request.LinkFiles is null)
        {
            _review.InvalidateFocus(document);
            bool clearedOverlay = _overlayServer.ClearForDocument(document);
            ClearFocusedOverlay();
            if (clearedOverlay)
            {
                uiDocument.RefreshActiveView();
            }
            removed = LinkHelper.RemoveDetachedAndDuplicateLinks(document, _logger, reportPaths);
            madeAbsolute = LinkHelper.SetAbsoluteLinkPaths(document, _logger);
        }

        var checks = request.Links
            .Select(group => (Item: group[0], Group: group, Check: LinkHelper.EnsureLinkLoaded(document, group[0].RevitPath, group[0].SourceModel, _logger, "report import")))
            .ToArray();
        if (request.LinkFiles is null)
        {
            // Any service of the section may run through an opening, so all its links are loaded with those of the report.
            // The status names the links of the report only; what became of the others is in the log.
            // A link whose report path is another folder is not loaded as a link of the section either.
            var unloaded = LinkHelper.FindSectionLinks(document, _logger).Where(link => !link.IsLoaded);
            foreach (LinkEntry link in unloaded.Where(link => !LinkFileRules.IsOtherFolderCopy(link, reportPaths)))
            {
                _ = LinkHelper.EnsureLinkLoaded(document, link.Path, link.TypeName ?? link.Name, _logger, "section", topLevelOnly: true);
            }
        }
        int loaded = checks.Count(pair => pair.Check.Status == LinkFileStatus.LoadedNow);
        string summary = request.Summary
            + (removed > 0 ? $"\nУдалено связей: {removed}" : "")
            + (madeAbsolute > 0 ? $"\nИсправлены пути связей: {madeAbsolute}" : "")
            + (loaded > 0 ? $"\nСвязей загружено: {loaded}" : "");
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
            return (new ClashHandlerUpdate($"{summary}\nПоиск связей: {notInProject.Length}…", null, false), []);
        }

        int loadedInPass2 = 0;
        int added = 0;
        foreach (var (item, group, _) in notInProject)
        {
            string[] candidates = request.LinkFiles!.TryGetValue(item, out string[]? files) ? files : [];
            // Any report element of the link can confirm it, so deleted elements do not reject the whole link.
            if (candidates.Length == 1)
            {
                LinkFileCheck recheck = LinkHelper.EnsureLinkLoaded(document, candidates[0], item.SourceModel, _logger, "report import (before add)");
                switch (recheck.Status)
                {
                    case LinkFileStatus.Loaded:
                        break;
                    case LinkFileStatus.LoadedNow:
                        loadedInPass2++;
                        break;
                    case LinkFileStatus.NotInProject when TryAddLink(document, candidates[0], group.Select(element => element.Id).ToArray()):
                        added++;
                        break;
                    default:
                        _unresolvedLinks.Add(Source(item));
                        break;
                }
            }
            else
            {
                string reason = candidates.Length == 0 ? "no file found" : $"ambiguous ({candidates.Length} files)";
                _logger.LogWarning("Link {Source} skipped: {Reason}", Source(item), reason);
                _unresolvedLinks.Add(Source(item));
            }
        }

        // "Found" uses zoom's rule (a placed loaded instance), so a loaded but unplaced link is reported too.
        // Reasons are already logged by EnsureLinkLoaded, the disk search and TryAddLink; the user sees file names only.
        List<LoadedLink> placed = GetLoadedLinks(document);
        ClashElement[] missing;
        string[] names;
        string[] placedNames;
        try
        {
            missing = checks
                .Where(pair => !placed.Any(link => pair.Item.MatchesLink(link.ModelName, link.ModelPath, link.CentralPath, link.TypeName)))
                .Select(pair => pair.Item)
                .ToArray();
            names = missing.Select(LinkFileName).ToArray();
            placedNames = placed
                .Select(link => link.TypeName ?? link.ModelName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        finally
        {
            DisposeLoadedLinks(placed);
        }
        if (names.Length == 0)
        {
            _logger.LogInformation("Report links: checked={Count}, loaded={Loaded}, added={Added}, missing=none",
                checks.Length, loaded + loadedInPass2, added);
        }
        else
        {
            _logger.LogWarning("Report links: checked={Count}, loaded={Loaded}, added={Added}, missing=[{Missing}], placed=[{Placed}]",
                checks.Length, loaded + loadedInPass2, added, string.Join(", ", names),
                placedNames.Length == 0 ? "none" : string.Join(", ", placedNames));
        }

        string status = summary
            + (loadedInPass2 > 0 ? $"\nЗагружено связей: {loadedInPass2}" : "")
            + (added > 0 ? $"\nПодключено связей: {added}" : "");
        if (names.Length > 0)
        {
            status += $"\nНе найдены связи: {string.Join(", ", names)}";
        }
        // Always: a link loaded by the first pass shows as already loaded here, yet the list was grouped before it.
        return (new ClashHandlerUpdate(status, null, false)
        {
            RegroupList = removed > 0 || request.Links.Length > 0,
            MissingLinks = missing,
            ReplaceMissingLinks = true,
            Severity = names.Length > 0 ? ClashMessageSeverity.Warning : ClashMessageSeverity.Info,
        }, names);
    }

    // The only form in which a link is named to the user.
    private static string LinkFileName(ClashElement item) => LinkFileRules.GetModelName(Source(item));

    private static string?[] GetAnchorPaths(string reportPath, string modelPath, string? centralPath, IEnumerable<LoadedLink> links) =>
        new[] { reportPath, centralPath, modelPath }
            .Concat(links.SelectMany(link => new[] { link.CentralPath, link.ModelPath }))
            .ToArray();

    internal static (string ModelName, string ModelPath, string? CentralPath) GetProjectKey(Document document) => (
        (ClashReportReader.GetExportModelName(document.Title) ?? document.Title)
            .TrimUserNameSuffix(document.Application.Username),
        document.PathName,
        FilePathHelper.TryGetCentralModelPath(document, _logger));

    private const string ReadOnlyText = "Модель только для чтения.";

    private static bool IsEditable(Document document) => !document.IsReadOnly && !document.IsFamilyDocument;

    private ClashHandlerUpdate Focus(UIDocument uiDocument, ClashFocusRequest focusRequest, BlockingPair? rejected = null)
    {
        ClashIssue issue = focusRequest.Issue;
        Document document = uiDocument.Document;
        if (!IsEditable(document))
        {
            InvalidateFocus(document);
            _logger.LogWarning("Clash {Clash}: document {Model} is read-only or a family", issue.Name, document.Title);
            return new ClashHandlerUpdate(ReadOnlyText, null, true) { Severity = ClashMessageSeverity.Warning };
        }

        var (modelName, modelPath, centralPath) = GetProjectKey(document);
        using var collected = new CollectedClashElements();
        CollectElements(document, issue, (modelName, modelPath, centralPath), collected);

        // Each missing link is checked against Manage Links and the disk; listed but unloaded links are loaded here.
        Dictionary<string, LinkFileCheck> linkChecks = collected.MissingLinks.ToDictionary(
            Source, item => LinkHelper.EnsureLinkLoaded(document, item.RevitPath, item.SourceModel, _logger, issue.Name));
        int autoLoaded = linkChecks.Values.Count(check => check.Status == LinkFileStatus.LoadedNow);
        bool recheckedLoaded = false;
        string? addedLinkPath = null;
        if (collected.LocalElements.Count > 0 && collected.MissingLinks.Count == 1
            && linkChecks[Source(collected.MissingLinks[0])].Status == LinkFileStatus.NotInProject
            && !_unresolvedLinks.Contains(Source(collected.MissingLinks[0])))
        {
            ClashElement missing = collected.MissingLinks[0];
            if (focusRequest.LinkFiles is not { } found)
            {
                InvalidateFocus(document);
                searchLinks(focusRequest, [missing], GetAnchorPaths(focusRequest.ReportPath, modelPath, centralPath, collected.LoadedLinks ?? []));
                return new ClashHandlerUpdate($"Поиск связи {LinkFileName(missing)}…", null, false);
            }
            // The search and TryAddLink log why a link was not added; the local element is still zoomed to below.
            string[] candidates = found.TryGetValue(missing, out string[]? files) ? files : [];
            if (candidates.Length == 1)
            {
                LinkFileCheck recheck = LinkHelper.EnsureLinkLoaded(document, candidates[0], missing.SourceModel, _logger, $"{issue.Name} (before add)");
                switch (recheck.Status)
                {
                    case LinkFileStatus.Loaded:
                        recheckedLoaded = true;
                        break;
                    case LinkFileStatus.LoadedNow:
                        autoLoaded++;
                        break;
                    case LinkFileStatus.NotInProject when TryAddLink(document, candidates[0], [missing.Id]):
                        addedLinkPath = candidates[0];
                        break;
                    default:
                        _unresolvedLinks.Add(Source(missing));
                        break;
                }
            }
            else
            {
                string reason = candidates.Length == 0 ? "no file found" : $"ambiguous ({candidates.Length} files)";
                _logger.LogWarning("Link {Source} skipped: {Reason}", Source(missing), reason);
                _unresolvedLinks.Add(Source(missing));
            }
        }

        if (autoLoaded > 0 || addedLinkPath is not null || recheckedLoaded)
        {
            // A freshly loaded link turns missing elements into linked ones, so collect again.
            collected.Reset();
            CollectElements(document, issue, (modelName, modelPath, centralPath), collected);
        }

        if (collected.MissingLinks.Count > 0)
        {
            InvalidateFocus(document);
            string missingLinkNames = string.Join(", ", collected.MissingLinks.Select(LinkFileName));
            _logger.LogWarning("Clash {Clash} in {Model}: links not loaded: {Links}; loaded links: {LoadedPaths}",
                issue.Name, modelName, string.Join(", ", collected.MissingLinks.Select(Source)),
                string.Join(", ", (collected.LoadedLinks ?? []).Select(link => link.ModelPath)));
            return new ClashHandlerUpdate($"Связь не найдена: {missingLinkNames}.", null, true)
            {
                MissingLinks = collected.MissingLinks.ToArray(),
                Severity = ClashMessageSeverity.Error,
            };
        }

        BlockingPair? blocker = rejected ?? (collected.LocalElements.Count > 0 || issue.Inner.Count > 0 ? FindBlocker(document, issue, collected) : null);
        ClashOpeningElement? expansion = blocker is null ? null : PipeExpansion(collected, blocker);
        bool diagnostic = blocker is not null && expansion is null && !MatchesSelection(collected, blocker);
        if (blocker is not null && blocker.First.Document.Equals(document))
        {
            collected.ClearIssueResults();
            if (diagnostic)
            {
                collected.Replacements.Clear();
            }
            collected.LocalElements.Add(blocker.First);
            if (blocker.Link is { } instance)
            {
                collected.LoadedLinks ??= GetLoadedLinks(document);
                LoadedLink link = collected.LoadedLinks.Single(item => item.Instance.Id == instance.Id);
                collected.LinkedGroups.Add([new LinkedClashElement(instance, blocker.Second, link.Transform)]);
            }
            else
            {
                collected.LocalElements.Add(blocker.Second);
            }
        }

        Box3D? localBox = CombineHostBoxes(collected.LocalElements, collected.Skipped);
        if (collected.Skipped.Count > 0)
        {
            string reasons = string.Join(", ", collected.Skipped);
            _logger.LogWarning("Коллизия {Clash} в {Model}, пропущены элементы: {Reasons}", issue.Name, modelName, reasons);
        }
        bool touchesProject = issue.TouchesProject(modelName, modelPath, centralPath);
        Box3D? clashPoint = null;
        if (localBox is not null || touchesProject)
        {
            IReadOnlyList<Box3D> pointAnchors = CollectPointAnchors(localBox, collected.LinkedGroups);
            clashPoint = ToInternalPoint(document, issue.PointMeters, pointAnchors);
        }
        if ((localBox ?? clashPoint) is not { } focusAnchor)
        {
            InvalidateFocus(document);
            _logger.LogWarning("Clash {Clash} in {Model}: no element with geometry in the active project (touchesProject={Touches})",
                issue.Name, modelName, touchesProject);
            if (touchesProject)
            {
                return new ClashHandlerUpdate("Элементы не найдены.", null, true) { Severity = ClashMessageSeverity.Error };
            }
            string[] sources = new[] { issue.FirstElement, issue.SecondElement }
                .OfType<ClashElement>()
                .Where(item => (item.RevitPath ?? item.SourceModel) is not null)
                .Select(LinkFileName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            string message = sources.Length == 0
                ? "Элементы не найдены."
                : $"Элементы в другой модели: {string.Join(", ", sources)}.";
            return new ClashHandlerUpdate(message, null, true) { Severity = ClashMessageSeverity.Error };
        }

        List<LinkedClashElement> linkedElements = SelectBestLinkedElements(collected.LinkedGroups, focusAnchor);
        RevitLinkInstance[] visibleLinks = linkedElements.Count > 0
            ? linkedElements.Select(item => item.Instance).Distinct().ToArray()
            : collected.MatchedLinkInstances.Distinct().ToArray();
        Element[] linkedElementList = linkedElements.Select(item => item.Element).ToArray();
        ElementId[] linkIds = visibleLinks.Select(link => link.Id).ToArray();
        using var sectionBox = new BoundingBoxXYZ();

        ClashOpeningPreview? latestPreview = null;
        ClashMessageSeverity focusSeverity = ClashMessageSeverity.Info;
        string statusMessage = _review.Show<PreparedPreview>(document,
            new(uiDocument.ActiveGraphicalView.Id, issue, ForceZone: rejected is not null), Prepare, Show);
        // A link this zoom brought in was not there when the list was merged.
        return new ClashHandlerUpdate(statusMessage, latestPreview, true) { RegroupList = autoLoaded > 0 || addedLinkPath is not null || recheckedLoaded, Severity = focusSeverity };

        (ElementId ViewId, PreparedPreview Preview) Prepare(ClashFocusMode mode)
        {
            (ElementId viewId, PreparedPreview preview, string? origin) = TransactionHelper.CreateTransaction(document, "Показать коллизию", () =>
            {
                // Looked up by name every time: a remembered id outlives an undo and follows a view the user renamed.
                (View3D target, string? viewOrigin) = ClashReviewView.GetOrCreate(document);
                // Start the review from the top/front/right corner; keep manual rotations while reviewing the open view.
                if (uiDocument.ActiveGraphicalView.Id != target.Id || !document.Equals(_lastFocusedDocument) || _lastFocusedViewId != target.Id)
                {
                    if (target.IsLocked)
                    {
                        target.Unlock();
                    }

                    using ViewOrientation3D current = target.GetOrientation();
                    using var orientation = new ViewOrientation3D(current.EyePosition, new XYZ(-1, 1, 2), new XYZ(-1, 1, -1));
                    target.SetOrientation(orientation);
                }
                // The opening preview is computed before the review view is activated.
                var openingContext = new FocusOpeningContext(document, issue, focusRequest.OpeningSettings, diagnostic, expansion, collected.AllLayersClear);
                var geometryInput = new FocusGeometryInput(
                    issue.Name, collected.LocalElements, linkedElements, localBox, clashPoint, mode, openingContext);
                FocusGeometryResult geometry = ClashFocusGeometry.ComputeFocusGeometry(geometryInput, focusRequest.ResolvedNeighbourIds);
                sectionBox.Min = new XYZ(geometry.FocusBox.MinX, geometry.FocusBox.MinY, geometry.FocusBox.MinZ);
                sectionBox.Max = new XYZ(geometry.FocusBox.MaxX, geometry.FocusBox.MaxY, geometry.FocusBox.MaxZ);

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

                Element[] painted = [.. collected.LocalElements, .. geometry.Neighbours];
                ClashVisibilityResult ensuredVisibility = ClashViewVisibility.EnsureVisible(
                    issue.Name, document, target, painted, visibleLinks, linkedElementList);
                Element? secondLocal = collected.LocalElements.Count == 2 ? collected.LocalElements[1] : null;
                ClashElementColors colors = ClashElementColorizer.Collect(painted, secondLocal);
                ClashElementColorizer.BeginFocus(target, colors, HighlightClash);
                var isolation = new ClashIsolationScope(
                    clashPoint,
                    UnitManager.MmToFoot(focusRequest.OpeningSettings.IsolationRadiusMm),
                    linkIds,
                    HighlightClash && geometry.Overlay?.DrawsLink == true);
                // The checkbox is available at the clash zone zoom only; at the first zoom of a clash the value is kept for the zone.
                bool isolated = IsolateClash && mode == ClashFocusMode.ClashZone && ClashViewVisibility.Isolate(target, isolation);
                return (target.Id, new PreparedPreview(target, ensuredVisibility, geometry.Overlay, geometry.OpeningPreview, mode, colors, isolation, isolated), viewOrigin);
            });

            if (origin is not null)
            {
                _logger.LogInformation("Clash review view {ViewName} (id={ViewId}): {Origin}",
                    NavisworksViewSelector.ServiceViewName, ElementIdHelper.GetRaw(viewId), origin);
            }
            return (viewId, preview);
        }

        (bool Zoomed, string Message) Show(PreparedPreview preview)
        {
            bool firstOpening = uiDocument.ActiveGraphicalView.Id != preview.View.Id
                || !document.Equals(_lastFocusedDocument) || _lastFocusedViewId != preview.View.Id;
            ClashVisibilityResult visibility = preview.Visibility;
            latestPreview = preview.OpeningPreview;
            _lastFocusedDocument = document;
            _lastFocusedViewId = preview.View.Id;
            _lastFocus = focusRequest;
            _lastBaseOverlay = preview.Overlay;
            _lastShown = (document, preview.View.Id, preview.Colors, preview.Isolation, preview.Isolated);
            UpdateOverlay(document, preview.View.Id, preview.OpeningPreview?.PreviewSegments);

            // Zoom only after the view window is current and repainted; a zoom issued while it is still opening is lost.
            if (!ViewHelper.ActivateAndRefresh(uiDocument, preview.View, _logger))
            {
                _overlayServer.Clear();
                ClearFocusedOverlay();
                latestPreview = null;
                focusSeverity = ClashMessageSeverity.Error;
                return (false, "3D-вид не открыт. См. журнал.");
            }
            if (firstOpening)
            {
                using var windows = new OpenViewWindows(uiDocument);
                if (windows.Find(preview.View.Id) is not null)
                {
                    foreach (UIView window in windows.All)
                    {
                        if (window.ViewId != preview.View.Id)
                        {
                            window.Close();
                        }
                    }
                    uiDocument.RefreshActiveView();
                }
            }
            ElementId[] ids = collected.LocalElements.Select(element => element.Id).ToArray();
            uiDocument.Selection.SetElementIds(ids);
            bool zoomed = ViewHelper.ZoomToBox(uiDocument, preview.View, sectionBox);
            if (!zoomed)
            {
                _logger.LogWarning("Clash {Clash}: no open window for view {View}, zoom skipped", issue.Name, preview.View.Name);
                _overlayServer.ClearForDocument(document);
                ClearFocusedOverlay();
                latestPreview = null;
            }
            uiDocument.UpdateAllOpenViews();
            uiDocument.RefreshActiveView();
            LogUndrawnElements(document, preview.View, issue.Name, collected.LocalElements);

            // Returning an unavailable preview keeps the ViewModel from re-querying HandleOpeningPreview and wiping the point-focus status.
            if (localBox is null && latestPreview is null && zoomed && issue.Status != ClashStatus.Resolved)
            {
                string unavailableReason = collected.Problems.Count == 0 && collected.LocalElements.Count > 0
                    ? "У элемента модели нет геометрии."
                    : DescribeUnresolved(collected);
                string buttonLabel = ClashOpeningPresentation.FormatButtonLabel(
                    ClashOpeningActionKind.Create, focusRequest.OpeningSettings.LocalHostMode);
                latestPreview = new ClashOpeningPreview(issue, false, unavailableReason, buttonLabel, false, [], [], ClashMessageSeverity.Warning);
            }

            if (blocker is not null)
            {
                _logger.LogInformation("Clash {Clash}: showing blocking pair {First}, {Second}, link instance {Link}",
                    issue.Name, ElementIdHelper.GetRaw(blocker.First.Id), ElementIdHelper.GetRaw(blocker.Second.Id),
                    blocker.Link is null ? 0 : ElementIdHelper.GetRaw(blocker.Link.Id));
            }
            string? blockerNote = blocker is not null && rejected is null
                ? $"{blocker.Reason}: ID {ElementIdHelper.GetRaw(blocker.First.Id)} и {ElementIdHelper.GetRaw(blocker.Second.Id)}"
                : null;
            string? addedLinkFileName = addedLinkPath is not null ? Path.GetFileName(addedLinkPath) : null;
            int knownMissingCount = collected.MissingInLoadedLinkCount + collected.MissingLinkItemCount;
            bool hasOtherSkippedLocal = collected.Skipped.Count > knownMissingCount;
            string? replacementNote = collected.Substituted ? string.Join(" ", collected.Replacements) : null;
            var summaryInput = new ClashFocusSummaryInput(
                issue.Name,
                HasLocalGeometry: localBox is not null,
                LocalCount: ids.Length,
                LinkedCount: linkedElements.Count,
                HasOverlay: preview.Overlay is not null,
                ClosedWorksets: visibility.ClosedWorksets,
                BlockedByView: visibility.BlockedByView,
                MissingInLoadedLinkCount: collected.MissingInLoadedLinkCount,
                Zoomed: zoomed,
                AutoLoadedLinks: autoLoaded,
                AddedLinkFileName: addedLinkFileName,
                HasOtherSkippedLocal: hasOtherSkippedLocal,
                BlockerNote: blockerNote,
                Diagnostic: diagnostic,
                ReplacementNote: replacementNote);
            (string summary, focusSeverity) = ClashFocusSummary.Format(summaryInput);
            _logger.LogInformation("Clash {Clash} shown in {Model}: mode={Mode}, local={Local}, linked={Linked}, byPoint={ByPoint}, overlayTriangles={Triangles}, zoomed={Zoomed}, skipped={Skipped}",
                issue.Name, modelName, preview.Mode, ids.Length, linkedElements.Count, localBox is null, preview.Overlay?.Triangles.Count ?? 0, zoomed, collected.Skipped.Count);
            return (zoomed, summary);
        }
    }

    private void UpdateOverlay(Document document, ElementId viewId, OverlaySegment[]? previewSegments)
    {
        _lastPreviewSegments = previewSegments;
        ClashOverlayGeometry? overlay = ClashGeometryExtractor.WithPreviewSegments(
            HighlightClash ? _lastBaseOverlay : null, previewSegments);
        _overlayServer.SetScene(document, viewId, overlay);
    }

    private ClashHandlerUpdate? HandleOpeningPreview(UIDocument uiDocument, ClashOpeningPreviewRequest request)
    {
        Document document = uiDocument.Document;
        if (!IsEditable(document))
        {
            _logger.LogInformation("Clash {Clash}: opening preview skipped, the document is read-only or a family", request.Issue.Name);
            return new ClashHandlerUpdate(null, null, true);
        }

        using var collected = new CollectedClashElements();
        ClashOpeningPreview? preview = null;
        if (TryResolveIssuePair(document, request.Issue, collected, out string pairError) is { } pair)
        {
            // The solids the pair search resolved are measured afresh.
            var previewRequest = new OpeningPreviewRequest(document, request.Issue, pair.First, pair.Second, request.OpeningSettings,
                AllLayersClear: collected.AllLayersClear);
            preview = ClashOpeningTask.TryBuildPreview(previewRequest);
        }
        else
        {
            _logger.LogWarning("Коллизия {Clash}: предпросмотр отверстия не построен: {Reason}", request.Issue.Name, pairError);
        }
        if (_lastFocusedDocument is not null && _lastFocusedDocument.Equals(document)
            && _lastFocusedViewId is { } viewId && ReferenceEquals(_lastFocus?.Issue, request.Issue))
        {
            UpdateOverlay(document, viewId, preview?.PreviewSegments);
            uiDocument.RefreshActiveView();
        }
        string note = pairError.Length > 0 ? pairError : string.Join(" ", collected.Replacements);
        return new ClashHandlerUpdate(note.Length > 0 ? note : null, preview, true) { Severity = ClashMessageSeverity.Warning };
    }

    private ClashHandlerUpdate HandleOpeningExecute(UIDocument uiDocument, ClashOpeningExecuteRequest request)
    {
        Document document = uiDocument.Document;
        if (!IsEditable(document))
        {
            _logger.LogWarning("ClashWorks opening execute skipped: document {Model} is read-only or a family", document.Title);
            return new ClashHandlerUpdate(ReadOnlyText, null, true) { Severity = ClashMessageSeverity.Warning };
        }
        // The window gates the button; this covers a zoom forgotten before Revit ran the request.
        if (!request.Issues.Any(issue => WasZoneZoomed(document, issue)))
        {
            _logger.LogWarning("ClashWorks: отверстие не выполнено, нет приближения зоны ни для одной из {Count} коллизий", request.Issues.Count);
            return new ClashHandlerUpdate("Приблизьте коллизию и повторите.", null, true) { Severity = ClashMessageSeverity.Warning };
        }

        using var collected = new CollectedClashElements();
        var resolvedPairs = new List<(ClashOpeningElement First, ClashOpeningElement Second)>(request.Issues.Count);
        foreach (ClashIssue issue in request.Issues)
        {
            collected.ClearIssueResults();
            if (TryResolveIssuePair(document, issue, collected, out string error) is not { } pair)
            {
                _logger.LogWarning("Коллизия {Clash}: отверстие не выполнено: {Reason}", issue.Name, error);
                return new ClashHandlerUpdate(error, null, true)
                {
                    MissingLinks = collected.MissingLinks.Count > 0 ? collected.MissingLinks.ToArray() : null,
                    Severity = ClashMessageSeverity.Error,
                };
            }
            resolvedPairs.Add(pair);
        }

        ClashIssue? singleIssue = request.Issues.Count == 1 ? request.Issues[0] : null;
        string clash = singleIssue is { } only ? only.Name : $"коллизий: {request.Issues.Count}";
        var planRequest = new OpeningPlanRequest(document, resolvedPairs, request.OpeningSettings, clash);
        ClashOpeningExecutionResult result = ClashOpeningTask.Execute(uiDocument, planRequest, singleIssue, request.ResolveOnly);
        ElementId? focusedViewId = _lastFocusedDocument is not null && _lastFocusedDocument.Equals(document) ? _lastFocusedViewId : null;
        if (result.Succeeded && focusedViewId is { } viewId)
        {
            if (result.IntersectionRemoved)
            {
                _lastBaseOverlay = ClashGeometryExtractor.WithoutIntersection(_lastBaseOverlay);
            }
            UpdateOverlay(document, viewId, null);
            uiDocument.RefreshActiveView();
        }
        if (result.Succeeded && result.ElementId is { } placedId
            && placedId.ToElementOrDefault(document) is { Category: not null } placedElement)
        {
            View3D? targetView = (focusedViewId?.ToElementOrDefault(document) as View3D) ?? uiDocument.ActiveView as View3D;
            if (targetView is not null)
            {
                LogUndrawnElements(document, targetView, clash, [placedElement]);
            }
        }

        // A task or opening that was already in place is resolved by the press itself.
        ClashIssue? resolve = null;
        bool statusSkipped = false;
        if (result.ResolveNow && singleIssue is not null)
        {
            if (CanResolve(document, singleIssue))
            {
                // A substitute says nothing about the reported element, so the point is checked before the status is
                // written. Not for a task: it leaves the elements crossing.
                bool hostIsLocal = collected.LocalElements.Any(element => element is Wall or Floor);
                if (collected.Substituted && request.OpeningSettings.ResolveMode(hostIsLocal) == ClashOpeningMode.Opening)
                {
                    CheckLayersClear(document, singleIssue);
                }
                resolve = singleIssue;
            }
            else
            {
                statusSkipped = singleIssue.Status != ClashStatus.Resolved;
                _logger.LogWarning(
                    "Clash {Clash}: the task or opening is already in place, but the clash cannot be marked resolved: {Reason}",
                    singleIssue.Name, _review.WhyNotResolvable(document, singleIssue));
            }
        }
        ClashMessageSeverity severity = result.Succeeded && !collected.Substituted && !statusSkipped ? ClashMessageSeverity.Success : ClashMessageSeverity.Warning;
        string message = collected.WithReplacements(result.Message) + (statusSkipped ? " Статус не записан." : "");
        return new ClashHandlerUpdate(message, result.UpdatedPreview, true, resolve) { Severity = severity };
    }

    private ClashHandlerUpdate HandleAutoFixStep(UIDocument uiDocument, ClashAutoFixStepRequest request)
    {
        if (request.IsCancelled?.Invoke() == true)
        {
            _logger.LogInformation("Clash {Clash}: auto-fix step aborted before start due to cancellation", request.Issue.Name);
            return new ClashHandlerUpdate(null, null, false)
            {
                Severity = ClashMessageSeverity.Warning,
                AutoFixStep = new ClashAutoFixStepResult(request.Issue, ClashFixOutcome.Skipped, "Автоисправление остановлено.", Aborted: true),
            };
        }

        Document document = uiDocument.Document;
        if (!IsEditable(document))
        {
            _logger.LogWarning("ClashWorks auto-fix skipped: document {Model} is read-only or a family", document.Title);
            return new ClashHandlerUpdate(ReadOnlyText, null, false)
            {
                Severity = ClashMessageSeverity.Warning,
                AutoFixStep = new ClashAutoFixStepResult(request.Issue, ClashFixOutcome.Skipped, ReadOnlyText, Aborted: true),
            };
        }

        if (request.IsFirstStep && InvalidateFocus(document))
        {
            uiDocument.RefreshActiveView();
        }

        using var collected = new CollectedClashElements();
        if (TryResolveIssuePair(document, request.Issue, collected, out string pairError) is not { } pair)
        {
            _logger.LogWarning("Clash {Clash}: auto-fix failed to resolve pair: {Reason}", request.Issue.Name, pairError);
            return new ClashHandlerUpdate(pairError, null, false)
            {
                MissingLinks = collected.MissingLinks.Count > 0 ? collected.MissingLinks.ToArray() : null,
                Severity = ClashMessageSeverity.Error,
                AutoFixStep = new ClashAutoFixStepResult(request.Issue, ClashFixOutcome.Failed, pairError),
            };
        }

        var planRequest = new OpeningPlanRequest(document, [pair], request.OpeningSettings, request.Issue.Name);
        ClashFixResult execution = ClashOpeningTask.ExecuteAutoFix(document, planRequest, request.WallGroupSettings, request.Issue);

        // A wall join can move the clashing volume away: done only when every layer is verified clear, in task mode too.
        bool layersChecked = execution.NoIntersection;
        if (layersChecked)
        {
            execution = ResolutionBlocker(document, request.Issue) is { } blocker
                ? ClashFixResult.Skipped(blocker)
                : new ClashFixResult(ClashFixOutcome.AlreadyCurrent, "Уже чисто!");
        }

        bool readyToResolve = false;
        bool resolutionCheckFailed = false;
        string message = collected.WithReplacements(execution.Message);
        bool canMarkResolved = request.OpeningSettings.AutoFixMarkResolved
            && request.Issue.HasStatusCell
            && execution.Outcome is ClashFixOutcome.Created or ClashFixOutcome.Updated or ClashFixOutcome.Merged
                or ClashFixOutcome.Joined or ClashFixOutcome.Trimmed or ClashFixOutcome.AlreadyCurrent;
        if (canMarkResolved)
        {
            bool needsCheck = !layersChecked && (request.OpeningSettings.LocalHostMode == ClashOpeningMode.Opening || execution.RequiresClearCheck);
            if (needsCheck && ResolutionBlocker(document, request.Issue) is { } reason)
            {
                resolutionCheckFailed = true;
                message = $"{message} Статус не изменён: {reason}";
            }
            readyToResolve = !resolutionCheckFailed;
        }

        long? elementId = execution.ElementId is { } id ? ElementIdHelper.GetRaw(id) : null;
        if (execution.Outcome is ClashFixOutcome.Skipped or ClashFixOutcome.Failed || resolutionCheckFailed)
        {
            _logger.LogWarning("Clash {Clash}: auto-fix outcome={Outcome}, id={ElementId}, readyToResolve={Ready}, message={Message}",
                request.Issue.Name, execution.Outcome, elementId, readyToResolve, message);
        }
        else
        {
            _logger.LogInformation("Clash {Clash}: auto-fix outcome={Outcome}, id={ElementId}, readyToResolve={Ready}, message={Message}",
                request.Issue.Name, execution.Outcome, elementId, readyToResolve, message);
        }

        ClashMessageSeverity severity = execution.Outcome == ClashFixOutcome.Failed
            ? ClashMessageSeverity.Error
            : execution.Outcome == ClashFixOutcome.Skipped || resolutionCheckFailed || collected.Substituted
                ? ClashMessageSeverity.Warning
                : ClashMessageSeverity.Info;
        return new ClashHandlerUpdate(null, null, false)
        {
            Severity = severity,
            AutoFixStep = new ClashAutoFixStepResult(request.Issue, execution.Outcome, message, readyToResolve, resolutionCheckFailed, execution.Abort, Substituted: collected.Substituted, Forbidden: execution.Forbidden),
        };
    }

    private ClashHandlerUpdate CheckResolution(UIDocument uiDocument, ClashResolveRequest request)
    {
        if (!CanResolve(request.Document, request.Issue))
        {
            _logger.LogWarning("Clash {Clash}: cannot be marked resolved: {Reason}",
                request.Issue.Name, _review.WhyNotResolvable(request.Document, request.Issue));
            throw new ClashOpeningException("Статус не записан. Приблизьте коллизию и повторите.");
        }

        // A preview only enables the button. Recheck the current model before writing the report.
        try
        {
            CheckLayersClear(request.Document, request.Issue);
            _review.SetClearIssue(request.Document, request.Issue);
        }
        catch (ClashOpeningException ex) when (ex.Pair is not null && _lastFocus is { } focus
            && ReferenceEquals(focus.Issue, request.Issue) && focus.Document.Equals(request.Document))
        {
            _logger.LogWarning(ex, "Resolution blocked: {Reason}", ex.Message);
            var shown = Focus(uiDocument, focus, ex.Pair);
            return shown with { StatusMessage = $"{ex.Message} {shown.StatusMessage}", Severity = ClashMessageSeverity.Warning };
        }

        return new ClashHandlerUpdate(null, null, false, request.Issue);
    }

    internal static string? ResolutionBlocker(Document document, ClashIssue issue, Action<BlockingPair>? onBlocked = null)
    {
        try
        {
            CheckLayersClear(document, issue);
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            if (ex is ClashOpeningException { Pair: { } pair })
            {
                onBlocked?.Invoke(pair);
            }
            _logger.LogWarning(ex, "Clash {Clash}: resolution check failed: {Reason}", issue.Name, ex.Message);
            return ex is ClashOpeningException ? ex.Message : "Пересечение не проверено.";
        }
    }

    // Throws unless the clash and every layer merged under it are clear.
    private static void CheckLayersClear(Document document, ClashIssue issue)
    {
        foreach (ClashIssue row in new[] { issue }.Concat(issue.Inner))
        {
            CheckNoIntersection(document, row);
        }
    }

    private static void CheckNoIntersection(Document document, ClashIssue issue)
    {
        var project = GetProjectKey(document);
        foreach (ClashElement? item in new[] { issue.FirstElement, issue.SecondElement })
        {
            if (item is not null && item.MatchesProject(project.ModelName, project.ModelPath, project.CentralPath)
                && ElementIdHelper.TryCreate(item.Id, out ElementId id) && document.GetElement(id) is null)
            {
                _logger.LogInformation("Clash {Clash}: local element {ElementId} deleted", issue.Name, item.Id);
                return;
            }
        }
        using var collected = new CollectedClashElements { AllowSubstitute = false };
        CollectElements(document, issue, project, collected);
        // The report's element is gone from a loaded link: what matters is that nothing of that link clashes there now.
        if (collected.MissingLinks.Count == 0 && collected.MissingInLoadedLinkCount == 1
            && collected.SearchAtPoint is { } search)
        {
            if (search.Failure is { } failure)
            {
                throw failure;
            }
            return;
        }
        if (collected.HasDeletedLinkedElement)
        {
            _logger.LogInformation("Clash {Clash}: linked element deleted", issue.Name);
            return;
        }
        var groups = collected.LocalElements.Select(element => new[] { new ClashOpeningElement(element) })
            .Concat(collected.LinkedGroups.Select(group => group.Select(linked =>
                new ClashOpeningElement(linked.Element, linked.Instance, linked.Transform)).ToArray())).ToArray();
        if (collected.MissingLinks.Count != 0 || groups.Length != 2)
        {
            throw new ClashOpeningException($"Коллизия {issue.Name}: {DescribeUnresolved(collected)}");
        }

        // If a model is placed more than once, every matching pair must be clear.
        List<ExtractedElementGeometry> seconds = [];
        try
        {
            foreach (ClashOpeningElement other in groups[1])
            {
                seconds.Add(ClashGeometryExtractor.ExtractElementSolidsAndMeshes(other.Element, other.ToProject));
            }
            foreach (ClashOpeningElement element in groups[0])
            {
                using var first = ClashGeometryExtractor.ExtractElementSolidsAndMeshes(element.Element, element.ToProject);
                for (int i = 0; i < seconds.Count; i++)
                {
                    var other = groups[1][i];
                    CheckGeometryPair(issue, first, seconds[i], new BlockingPair(element.Element, other.Element, other.Link));
                }
            }
        }
        finally
        {
            foreach (ExtractedElementGeometry second in seconds)
            {
                second.Dispose();
            }
        }
        _logger.LogInformation("Clash {Clash}: resolution checked, no solid intersection", issue.Name);
    }

    private static Box3D ToLinkPoint(LoadedLink link, Box3D hostPoint)
    {
        using Transform inverse = link.Transform.Inverse;
        XYZ point = inverse.OfPoint(new XYZ(hostPoint.MinX, hostPoint.MinY, hostPoint.MinZ));
        return new Box3D(point.X, point.Y, point.Z, point.X, point.Y, point.Z);
    }

    private static void CheckGeometryPair(ClashIssue issue, ExtractedElementGeometry first, ExtractedElementGeometry second, BlockingPair pair)
    {
        if (first.Solids.Count == 0 || second.Solids.Count == 0 || first.Meshes.Count != 0 || second.Meshes.Count != 0)
        {
            throw PairFailure(issue, pair, "пересечение не проверено");
        }

        using var result = ClashGeometryExtractor.TryComputeSolidIntersections(first.Solids, second.Solids);
        if (result.Intersects != false)
        {
            throw PairFailure(issue, pair, result.Intersects == true ? "пересечение осталось" : "пересечение не проверено", result.Error);
        }
    }

    private static ClashOpeningException PairFailure(ClashIssue issue, BlockingPair pair, string reason, Exception? error = null)
    {
        string link = pair.Link is null ? "" : $" в связи {pair.Second.Document.Title} (экземпляр {ElementIdHelper.GetRaw(pair.Link.Id)})";
        string message = $"Коллизия {issue.Name}: {reason}. ID {ElementIdHelper.GetRaw(pair.First.Id)} и «{pair.Second.Name}» (ID {ElementIdHelper.GetRaw(pair.Second.Id)}){link}.";
        var blocked = pair with { Reason = reason };
        return error is null ? new ClashOpeningException(message) { Pair = blocked }
            : new ClashOpeningException(message, error) { Pair = blocked, Details = error.Message };
    }

    private static BlockingPair? FindBlocker(Document document, ClashIssue issue, CollectedClashElements collected)
    {
        if (!collected.ResolvedFromType && collected.SearchAtPoint is null && collected.MissingInLoadedLinkCount == 0 && issue.Inner.Count == 0
            && collected.LinkedGroups.All(group => group.Count == 1))
        {
            return null;
        }
        if (collected.SearchAtPoint is { } search && (search.Failure is not null || issue.Inner.Count == 0))
        {
            return search.Failure?.Pair;
        }
        BlockingPair? blocker = null;
        collected.AllLayersClear = ResolutionBlocker(document, issue, pair => blocker = pair) is null;
        return blocker;
    }

    private static ClashOpeningElement? PipeExpansion(CollectedClashElements collected, BlockingPair blocker)
    {
        if (collected.SearchAtPoint is not { Pipes: { Length: > 0 } pipes, Selected: { } selected, Failure.Pair: { } pair }
            || blocker.Link?.Id != selected.Instance.Id || pair.First.Id != blocker.First.Id || pair.Second.Id != blocker.Second.Id)
        {
            return null;
        }
        return new ClashOpeningElement(pipes[0], selected.Instance, selected.Transform)
        {
            BlockingPipes = pipes,
            PointGeometry = collected.PointGeometry,
        };
    }

    private static bool MatchesSelection(CollectedClashElements collected, BlockingPair pair) =>
        collected.LocalElements.Any(item => item.Id == pair.First.Id)
        && (pair.Link is null
            ? collected.LocalElements.Any(item => item.Id == pair.Second.Id)
            : collected.LinkedGroups.SelectMany(group => group).Any(item =>
                item.Instance.Id == pair.Link.Id && item.Element.Id == pair.Second.Id));

    private static (ClashOpeningElement First, ClashOpeningElement Second)? TryResolveIssuePair(Document document, ClashIssue issue, CollectedClashElements collected, out string error)
    {
        var project = GetProjectKey(document);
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
            error = $"Связь не найдена: {missingNames}.";
            return null;
        }

        if (FindBlocker(document, issue, collected) is { } blocker)
        {
            if (!MatchesSelection(collected, blocker))
            {
                if (PipeExpansion(collected, blocker) is { } expansion)
                {
                    error = string.Empty;
                    return (new ClashOpeningElement(blocker.First), expansion);
                }
                error = $"Не исправлено: мешает другая пара (ID {ElementIdHelper.GetRaw(blocker.First.Id)} и {ElementIdHelper.GetRaw(blocker.Second.Id)}).";
                return null;
            }
            if (blocker.Link is { } instance)
            {
                foreach (var group in collected.LinkedGroups)
                {
                    group.RemoveAll(item => item.Instance.Id != instance.Id);
                }
            }
        }

        var elements = new List<ClashOpeningElement>(2);
        foreach (Element local in collected.LocalElements)
        {
            elements.Add(new ClashOpeningElement(local).ForOpening());
        }

        if (collected.LinkedGroups.Count > 0)
        {
            if (collected.LinkedGroups.All(group => group.Count == 1))
            {
                foreach (List<LinkedClashElement> group in collected.LinkedGroups)
                {
                    elements.Add(new ClashOpeningElement(group[0].Element, group[0].Instance, group[0].Transform).ForOpening());
                }
            }
            else if (collected.LocalElements.Count > 0
                && CombineHostBoxes(collected.LocalElements, collected.Skipped) is { } localBounds)
            {
                List<LinkedClashElement> bestLinked = SelectBestLinkedElements(collected.LinkedGroups, localBounds);
                foreach (LinkedClashElement linked in bestLinked)
                {
                    elements.Add(new ClashOpeningElement(linked.Element, linked.Instance, linked.Transform).ForOpening());
                }
            }
        }

        if (elements.Count != 2)
        {
            error = DescribeUnresolved(collected);
            return null;
        }

        error = "";
        return (elements[0], elements[1]);
    }

    // No problem recorded means both IDs were found but did not give two distinct elements.
    private static string DescribeUnresolved(CollectedClashElements collected) => collected.Problems.Count > 0
        ? string.Join(" ", collected.Problems)
        : "Пара не определена: одинаковые ID или повтор связи.";

    private void ClearFocusedOverlay()
    {
        _lastFocusedDocument = null;
        _lastFocusedViewId = null;
        _lastFocus = null;
        _lastBaseOverlay = null;
        _lastPreviewSegments = null;
        LiftIsolation(clearHighlights: true);
    }

    // The overlay draws the linked element, so a view that loses it must not stay isolated. Call outside a transaction.
    private void LiftIsolation(bool clearHighlights = false)
    {
        if (_lastShown is not { } shown)
        {
            return;
        }

        _lastShown = null;
        // Only what was applied is lifted, whatever the checkbox says now: the user's own hide/isolate stays.
        if ((!shown.Isolated && !clearHighlights) || !shown.Document.IsValidObject || !IsEditable(shown.Document)
            || shown.ViewId.ToElementOrDefault(shown.Document) is not View3D view)
        {
            return;
        }

        try
        {
            TransactionHelper.CreateTransaction(shown.Document, "Закрыть показ коллизии", () =>
            {
                if (shown.Isolated)
                {
                    ClashViewVisibility.DisableTemporaryHideIsolate(view);
                }
                if (clearHighlights)
                {
                    ClashElementColorizer.Clear(view);
                }
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Cosmetic: the request that follows must still run.
            _logger.LogWarning(ex, "Could not clear the previous clash view");
        }
    }

    private bool InvalidateFocus(Document document)
    {
        _review.InvalidateFocus(document);
        bool clearedOverlay = false;
        if (_lastFocusedDocument is not null && _lastFocusedDocument.Equals(document))
        {
            clearedOverlay = _overlayServer.ClearForDocument(document);
            ClearFocusedOverlay();
        }
        return clearedOverlay;
    }

    private static void CollectElements(Document document, ClashIssue issue, (string ModelName, string ModelPath, string? CentralPath) project, CollectedClashElements state)
    {
        // Resolve the local anchor before converting a linked type's report point.
        bool firstLocal = issue.FirstElement?.MatchesProject(project.ModelName, project.ModelPath, project.CentralPath) == true;
        bool secondLocal = issue.SecondElement?.MatchesProject(project.ModelName, project.ModelPath, project.CentralPath) == true;
        if (secondLocal && !firstLocal)
        {
            AddElement(issue.SecondElement, itemNumber: 2);
            AddElement(issue.FirstElement, itemNumber: 1);
        }
        else
        {
            AddElement(issue.FirstElement, itemNumber: 1);
            AddElement(issue.SecondElement, itemNumber: 2);
        }

        void AddElement(ClashElement? item, int itemNumber)
        {
            if (item is null)
            {
                state.Skipped.Add($"элемент {itemNumber} без ID Revit");
                state.Problems.Add($"У элемента {itemNumber} в отчёте нет ID.");
                return;
            }
            if (!ElementIdHelper.TryCreate(item.Id, out ElementId id))
            {
                state.Skipped.Add($"элемент {itemNumber} ID {item.Id} вне допустимого диапазона");
                state.Problems.Add($"У элемента {itemNumber} в отчёте неверный ID {item.Id}.");
                return;
            }
            if (itemNumber == 1 ? firstLocal : secondLocal)
            {
                Element? element = id.ToElementOrDefault(document);
                if (element is null or RevitLinkInstance or ElementType)
                {
                    state.Skipped.Add($"элемент {itemNumber} ID {item.Id} не является экземпляром этой модели (найдено: {element?.GetType().Name ?? "ничего"})");
                    state.Problems.Add($"Элемент {itemNumber} (ID {item.Id}) не найден, возможно удалён.");
                }
                else if (!state.LocalElements.Any(existing => existing.Id == id))
                {
                    state.LocalElements.Add(element);
                }
                return;
            }

            state.LoadedLinks ??= GetLoadedLinks(document);
            List<LoadedLink> matchedLinks = state.LoadedLinks
                .Where(link => item.MatchesProject(link.ModelName, link.ModelPath, link.CentralPath))
                .ToList();
            if (matchedLinks.Count == 0)
            {
                matchedLinks = state.LoadedLinks
                    .Where(link => item.MatchesLink(link.ModelName, link.ModelPath, link.CentralPath, link.TypeName))
                    .ToList();
            }

            bool linkLoaded = matchedLinks.Count > 0;
            bool allMissing = linkLoaded;
            var candidates = new List<LinkedClashElement>();
            List<(LoadedLink Link, FamilySymbol Symbol)>? symbols = null;
            var misses = new List<string>();
            string? symbolProblem = null;
            foreach (LoadedLink link in matchedLinks)
            {
                state.MatchedLinkInstances.Add(link.Instance);

                Element? linked = id.ToElementOrDefault(link.Document);
                allMissing &= linked is null;
                if (linked is FamilySymbol symbol)
                {
                    symbols ??= [];
                    symbols.Add((link, symbol));
                }
                else if (linked is not null and not RevitLinkInstance and not ElementType)
                {
                    candidates.Add(new LinkedClashElement(link.Instance, linked, link.Transform));
                }
                else
                {
                    misses.Add($"{link.ModelPath} -> {linked?.GetType().Name ?? "ничего"}");
                }
            }

            if (candidates.Count == 0 && symbols is not null)
            {
                // The resolution check must not take a neighbour for the reported element: it would skip the look at everything else at the point.
                int reachMm = state.AllowSubstitute ? InstanceToleranceMm : ResolutionSymbolToleranceMm;
                LinkedClashElement? match = ResolveLinkedSymbol(document, issue, state.LocalElements, symbols, reachMm, misses, out symbolProblem);
                if (match is not null)
                {
                    state.ResolvedFromType = true;
                    candidates.Add(match);
                    _logger.LogInformation("Clash {Clash}: linked type {TypeId} resolved to instance {InstanceId} in link {LinkId}",
                        issue.Name, item.Id, ElementIdHelper.GetRaw(match.Element.Id), ElementIdHelper.GetRaw(match.Instance.Id));
                }
            }
            state.SearchAtPoint = candidates.Count == 0 && linkLoaded
                ? FindLinkedAtPoint(document, issue, state,
                    new PointCandidateSource(matchedLinks, itemNumber == 1 ? issue.FirstElementName : issue.SecondElementName, symbols))
                : null;
            if (state.AllowSubstitute && state.SearchAtPoint?.Selected is { } atPoint)
            {
                candidates.Add(atPoint);
                state.Replacements.Add($"{issue.Name}: элемент {itemNumber} (ID {item.Id}) не найден в связи {LinkFileName(item)}, "
                    + $"взят «{atPoint.Element.Name}» (ID {ElementIdHelper.GetRaw(atPoint.Element.Id)}) у точки коллизии.");
                _logger.LogWarning("Clash {Clash}: element {ItemId} not found, took {InstanceId} standing at the clash point in link {LinkId}",
                    issue.Name, item.Id, ElementIdHelper.GetRaw(atPoint.Element.Id), ElementIdHelper.GetRaw(atPoint.Instance.Id));
            }
            if (candidates.Count > 0)
            {
                state.LinkedGroups.Add(candidates);
                return;
            }

            string source = Source(item);
            state.Skipped.Add(linkLoaded
                ? $"элемент {itemNumber} ID {item.Id} не найден в загруженной связи {source} ({string.Join("; ", misses)})"
                : $"элемент {itemNumber} ID {item.Id} из связи {source}");
            string where = $"Элемент {itemNumber} (ID {item.Id}, связь {LinkFileName(item)})";
            state.Problems.Add(symbolProblem is not null ? $"{where}: {symbolProblem}"
                : linkLoaded ? $"{where} не найден, возможно удалён."
                : $"{where} не найден: связь не загружена.");
            if (linkLoaded)
            {
                state.MissingInLoadedLinkCount++;
                state.HasDeletedLinkedElement |= allMissing;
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

    // How far from the report's point an element still counts as the clashing one.
    private const int InstanceToleranceMm = 300;
    private static readonly double InstanceToleranceFeet = UnitManager.MmToFoot(InstanceToleranceMm);
    private const int ResolutionSymbolToleranceMm = 50;
    private static readonly double SizeToleranceFeet = UnitManager.MmToFoot(10);

    private static LinkedClashElement? ResolveLinkedSymbol(Document document, ClashIssue issue, IReadOnlyList<Element> locals, List<(LoadedLink Link, FamilySymbol Symbol)> symbols, int reachMm, List<string> misses, out string? problem)
    {
        problem = null;
        if (TryGetClashPoint(document, issue, locals) is not { } point)
        {
            misses.Add("нет пригодной точки коллизии");
            problem = "в отчёте тип без элемента, по точке не найти.";
            return null;
        }

        double reach = UnitManager.MmToFoot(reachMm);
        var instances = new NearestClashInstance<LinkedClashElement>(reach);
        var seen = new List<(double Feet, long Id)>();
        foreach ((LoadedLink link, FamilySymbol symbol) in symbols)
        {
            CollectInstances(link, symbol, point, instances, seen);
        }
        if (instances.Match is null)
        {
            string nearest = string.Join(", ", seen.OrderBy(item => item.Feet).Take(3)
                .Select(item => $"{item.Id}: {UnitManager.FootToMm(item.Feet):F0} мм"));
            int within = seen.Count(item => item.Feet <= reach);
            misses.Add($"нет единственного экземпляра в {reachMm} мм: рядом {within} из {seen.Count}, ближайшие [{nearest}]");
            if (seen.Count == 0 && IsTypeUnused(symbols))
            {
                problem = "в связи нет элементов этого типа.";
            }
            else
            {
                string found = within > 0 ? "подходящих несколько"
                    : seen.Count > 0 ? $"ближайший в {UnitManager.FootToMm(seen.Min(item => item.Feet)):F0} мм"
                    : "у элементов этого типа нет габаритов";
                problem = $"в отчёте тип без элемента; в {reachMm} мм от точки нужен один: {found}.";
            }
        }
        return instances.Match;
    }

    private sealed record PointSearch(LinkedClashElement? Selected, ClashOpeningException? Failure, Element[]? Pipes = null);
    private sealed record PointCandidateSource(List<LoadedLink> Links, string Name, List<(LoadedLink Link, FamilySymbol Symbol)>? Symbols);

    // Name and size rank candidates. A crossing at the point can belong to a different type.
    private static PointSearch? FindLinkedAtPoint(Document document, ClashIssue issue, CollectedClashElements state, PointCandidateSource source)
    {
        var locals = state.LocalElements;
        var (links, name, symbols) = source;
        if (TryGetClashPoint(document, issue, locals) is not { } point)
        {
            _logger.LogInformation("Clash {Clash}: clash point not searched: no usable point or not exactly one local element (local={Local})",
                issue.Name, locals.Count);
            return null;
        }

        bool unusedType = symbols is not null && IsTypeUnused(symbols);
        var near = new List<(LinkedClashElement Candidate, bool Alike, double Feet)>();
        var neighbours = new List<LinkedClashElement>();
        state.PointGeometry?.Dispose();
        var geometry = new ClashPointGeometry(locals[0]);
        state.PointGeometry = geometry;
        ExtractedElementGeometry local = geometry.Host;
        foreach (LoadedLink link in links)
        {
            Box3D linkPoint = ToLinkPoint(link, point);
            Box3D[] sizes = symbols?.Where(item => ReferenceEquals(item.Link.Instance, link.Instance))
                .Select(item => SymbolBox(item.Symbol)).OfType<Box3D>().ToArray() ?? [];
            foreach ((Element element, Box3D box) in ClashNeighbourSearch.ModelElementsNear(link.Document, linkPoint, InstanceToleranceFeet))
            {
                var candidate = new LinkedClashElement(link.Instance, element, link.Transform);
                neighbours.Add(candidate);
                bool alike = (name.Length > 0 && string.Equals(element.Name, name, StringComparison.OrdinalIgnoreCase))
                    || sizes.Any(size => ClashSectionBoxMath.SameSize(size, box, SizeToleranceFeet));
                double feet = Math.Sqrt(linkPoint.SquaredDistanceTo(box));
                // Insulation can clash, but no opening is made for it.
                if (element is not InsulationLiningBase)
                {
                    near.Add((candidate, alike, feet));
                }
            }
        }

        var boxes = local.Solids.Select(ClashGeometryExtractor.TrySolidBounds).ToArray();
        var checks = new Dictionary<LinkedClashElement, PointCheck>();
        PointCheck Check(LinkedClashElement candidate)
        {
            if (!checks.TryGetValue(candidate, out var check))
            {
                checks[candidate] = check = CompareAtPoint(geometry, boxes, candidate, point);
                // The verdict is enough for status checks. Only a slab expansion can borrow the solids.
                if (!state.AllowSubstitute || locals[0] is not Floor || candidate.Element is not (Pipe or InsulationLiningBase))
                {
                    geometry.Release(candidate);
                }
            }
            return check;
        }

        bool Clashes(LinkedClashElement candidate) => Check(candidate).Location == PointIntersection.AtPoint;

        var checksForSelection = new NearestClashInstance<LinkedClashElement>.Checks(Clashes,
            candidate => IsClear(candidate, asTask: false), candidate => IsClear(candidate, asTask: true));
        LinkedClashElement? taken = NearestClashInstance<LinkedClashElement>.Substitute(near, checksForSelection, unusedType);
        if (taken is null)
        {
            string reported = symbols is null ? "none"
                : string.Join(", ", symbols.Select(item => $"{ElementIdHelper.GetRaw(item.Symbol.Id)} ({item.Symbol.FamilyName}: {item.Symbol.Name})"));
            IEnumerable<string> rejected = near.Select(item => DescribeAtPoint(item.Candidate.Element, item.Feet, Verdict(item.Candidate)));
            _logger.LogInformation("Clash {Clash}: nothing taken at the clash point {Point} (mm), reported type={Type}, within {Reach} mm: [{Seen}]",
                issue.Name, ClashGeometryBounds.DescribeMm(point), reported, InstanceToleranceMm, string.Join("; ", rejected));
        }
        // A clear substitute cannot clear the entire zone. Insulation can block a status, too.
        if (taken is not null && Clashes(taken))
        {
            return new PointSearch(taken, Blocked(taken, Check(taken)));
        }
        foreach (var neighbour in neighbours)
        {
            var check = Check(neighbour);
            if (check.Location is PointIntersection.AtPoint or PointIntersection.Unknown)
            {
                Element[]? pipes = null;
                if (state.AllowSubstitute && locals[0] is Floor && taken?.Instance.Id == neighbour.Instance.Id
                    && AsPipe(neighbour) is { } first)
                {
                    var seen = new HashSet<ElementId> { first.Id };
                    var blocking = new List<Element> { first };
                    foreach (var item in neighbours)
                    {
                        if (item.Instance.Id != neighbour.Instance.Id || ReferenceEquals(item, neighbour)
                            || AsPipe(item) is not { } pipe || seen.Contains(pipe.Id))
                        {
                            continue;
                        }
                        if (Check(item).Location is PointIntersection.AtPoint or PointIntersection.Unknown)
                        {
                            seen.Add(pipe.Id);
                            blocking.Add(pipe);
                        }
                    }
                    pipes = [.. blocking];
                }
                return new PointSearch(taken, Blocked(neighbour, check), pipes);
            }
        }
        var failure = local.Solids.Count == 0 || local.Meshes.Count != 0
            ? new ClashOpeningException($"Коллизия {issue.Name}: пересечение не проверено.")
            : null;
        return new PointSearch(taken, failure);

        static Pipe? AsPipe(LinkedClashElement item) =>
            new ClashOpeningElement(item.Element).ForOpening().Element as Pipe;

        ClashOpeningException Blocked(LinkedClashElement item, PointCheck check) =>
            PairFailure(issue, new BlockingPair(locals[0], item.Element, item.Instance),
                check.Location == PointIntersection.AtPoint ? "пересечение осталось" : "пересечение не проверено", check.Error);

        bool IsClear(LinkedClashElement candidate, bool asTask) => Check(candidate).Location == PointIntersection.Clear
            && ClashOpeningGeometry.TryGetServiceKind(candidate.Element, out ClashOpeningServiceKind kind)
            && kind == ClashOpeningServiceKind.Task == asTask;

        string Verdict(LinkedClashElement candidate) => checks.TryGetValue(candidate, out var check)
            ? check.Location?.ToString() ?? "no geometry"
            : "not compared";
    }

    private static string DescribeAtPoint(Element element, double feet, string reason) =>
        $"{ElementIdHelper.GetRaw(element.Id)} ({element.Category?.Name}, {element.Name}, type {ElementIdHelper.GetRaw(element.GetTypeId())}, {UnitManager.FootToMm(feet):F0} mm): {reason}";

    // A geometry-free neighbour is ignored. A mesh or failed operation is inconclusive.
    private sealed record PointCheck(PointIntersection? Location, Exception? Error = null);

    private static PointCheck CompareAtPoint(ClashPointGeometry geometry, Box3D?[] boxes, LinkedClashElement candidate, Box3D point)
    {
        ExtractedElementGeometry local = geometry.Host;
        ExtractedElementGeometry other = geometry.Linked(candidate);
        if (other.Solids.Count == 0 && other.Meshes.Count == 0)
        {
            return new PointCheck(null);
        }
        if (local.Meshes.Count != 0 || other.Meshes.Count != 0)
        {
            return new PointCheck(PointIntersection.Unknown);
        }
        var result = geometry.Intersection(candidate, boxes);
        if (result.Error is not null)
        {
            return new PointCheck(PointIntersection.Unknown, result.Error);
        }
        var pieces = result.Solids.Select(ClashGeometryExtractor.TrySolidBounds);
        return new PointCheck(ClashSectionBoxMath.LocateIntersection(point, pieces, InstanceToleranceFeet));
    }

    private static Box3D? SymbolBox(FamilySymbol symbol)
    {
        using var options = new Options();
        using GeometryElement? geometry = symbol.get_Geometry(options);
        using BoundingBoxXYZ? box = geometry?.GetBoundingBox();
        return box is null ? null : new Box3D(box.Min.X, box.Min.Y, box.Min.Z, box.Max.X, box.Max.Y, box.Max.Z);
    }

    // Counts instances without model bounds too: they are not measurable, but the type is in use.
    private static bool IsTypeUnused(List<(LoadedLink Link, FamilySymbol Symbol)> symbols) => symbols.All(item =>
    {
        using var ofType = new FamilyInstanceFilter(item.Link.Document, item.Symbol.Id);
        using var collector = new FilteredElementCollector(item.Link.Document);
        return collector.WherePasses(ofType).FirstElementId() == ElementId.InvalidElementId;
    });

    private static void CollectInstances(LoadedLink link, FamilySymbol symbol, Box3D point,
        NearestClashInstance<LinkedClashElement> matches, List<(double Feet, long Id)> seen)
    {
        Box3D linkPoint = ToLinkPoint(link, point);
        using var ofType = new FamilyInstanceFilter(link.Document, symbol.Id);
        using var collector = new FilteredElementCollector(link.Document);
        // Every instance of the type, so the log shows how far the nearest one is when none is close enough.
        foreach (Element instance in collector.WherePasses(ofType))
        {
            if (ClashGeometryExtractor.TryGetHostBox(instance) is not { } box)
            {
                _logger.LogWarning("Linked instance {Id} has no model bounds", ElementIdHelper.GetRaw(instance.Id));
                continue;
            }
            var candidate = new LinkedClashElement(link.Instance, instance, link.Transform);
            seen.Add((matches.Consider(candidate, linkPoint, box), ElementIdHelper.GetRaw(instance.Id)));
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

    // The report's point, placed by the one local element; null when either is missing.
    private static Box3D? TryGetClashPoint(Document document, ClashIssue issue, IReadOnlyList<Element> locals) =>
        locals.Count == 1 && ClashGeometryExtractor.TryGetHostBox(locals[0]) is { } anchor
            ? ToInternalPoint(document, issue.PointMeters, [anchor])
            : null;

    private static IReadOnlyList<Box3D> CollectPointAnchors(Box3D? localBox, IReadOnlyList<List<LinkedClashElement>> linkedGroups) =>
        localBox is { } local
            ? [local]
            : [.. linkedGroups.SelectMany(group => group).Select(linked => ClashGeometryExtractor.TryGetHostBox(linked.Element, linked.Transform)).OfType<Box3D>()];

    // The NWC may be exported in shared or internal coordinates, so the candidate nearest any anchor wins;
    // without anchors, the first candidate with nearby model geometry wins (shared comes first: Navisworks' default).
    private static Box3D? ToInternalPoint(Document document, (double X, double Y, double Z)? meters, IReadOnlyList<Box3D> anchorBoxes)
    {
        if (meters is not { } p)
        {
            return null;
        }

        double feetPerMetre = UnitManager.MmToFoot(1000.0);
        double x = p.X * feetPerMetre;
        double y = p.Y * feetPerMetre;
        double z = p.Z * feetPerMetre;
        double distanceSquared = x * x + y * y + z * z;
        if (double.IsInfinity(distanceSquared) || double.IsNaN(distanceSquared))
        {
            return null;
        }
        var raw = new XYZ(x, y, z);
        // GetTotalTransform maps shared to internal coordinates (checked on Конфликт190: the point lands on the wall face).
        using Transform sharedToInternal = document.ActiveProjectLocation.GetTotalTransform();
        Box3D sharedPoint = ToPointBox(sharedToInternal.OfPoint(raw));
        Box3D internalPoint = ToPointBox(raw);
        Func<Box3D, bool>? nearbyModelCheck = anchorBoxes.Count > 0 ? null : HasNearbyModel;
        return ClashSectionBoxMath.PickPointCandidate(sharedPoint, internalPoint, anchorBoxes, nearbyModelCheck);

        static Box3D ToPointBox(XYZ point) => new(point.X, point.Y, point.Z, point.X, point.Y, point.Z);
        bool HasNearbyModel(Box3D candidate) => ClashNeighbourSearch.ModelElementsNear(document, candidate, PointModelSearchRadiusFeet).Any();
    }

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
            string workset = ClashOpeningHostedFamily.DescribeWorkset(document, element, view);
            string designOption = element.DesignOption?.Name ?? "main";
            _logger.LogWarning(
                "Clash {Clash}: element {Id} ({Category}) is not drawn on view {View}: hiddenElement={Hidden}, hiddenCategory={HiddenCategory}, workset={Workset}, designOption={DesignOption}, hidingFilters={Filters}",
                clash, ElementIdHelper.GetRaw(element.Id), element.Category?.Name ?? "-", view.Name, element.IsHidden(view),
                element.Category is { } category && view.GetCategoryHidden(category.Id),
                workset,
                designOption,
                hidingFilters.Length == 0 ? "-" : string.Join(", ", hidingFilters));
        }
    }

    private ClashHandlerUpdate ApplyViewOptions(UIDocument uiDocument, bool updateHighlight)
    {
        Document document = uiDocument.Document;
        if (!IsEditable(document) || _lastShown is not { } shown || !shown.Document.Equals(document)
            || shown.ViewId.ToElementOrDefault(document) is not View3D view)
        {
            string? message = updateHighlight ? "Подкраска изменится при следующем приближении."
                : IsolateClash ? "Изоляция применится при следующем приближении." : null;
            return new ClashHandlerUpdate(message, null, false);
        }

        // Without the green overlay the isolated view must keep the actual link instance visible.
        bool linkDrawn = HighlightClash && _lastBaseOverlay?.DrawsLink == true;
        ClashIsolationScope scope = shown.Isolation with { LinkDrawn = linkDrawn };
        bool isolated = shown.Isolated && view.IsTemporaryHideIsolateActive();
        bool changeIsolation = updateHighlight
            ? isolated && linkDrawn != shown.Isolation.LinkDrawn
            : IsolateClash || shown.Isolated;
        if (updateHighlight || changeIsolation)
        {
            TransactionHelper.CreateTransaction(document, updateHighlight ? "Подкраска коллизии" : "Изоляция коллизии", () =>
            {
                if (updateHighlight)
                {
                    ClashElementColorizer.Apply(view, shown.Colors, HighlightClash);
                }
                if (changeIsolation)
                {
                    ClashViewVisibility.DisableTemporaryHideIsolate(view);
                    isolated = IsolateClash && ClashViewVisibility.Isolate(view, scope);
                }
            });
            _lastShown = shown with { Isolation = scope, Isolated = isolated };
            if (updateHighlight)
            {
                UpdateOverlay(document, view.Id, _lastPreviewSegments);
            }
            uiDocument.RefreshActiveView();
        }

        return new ClashHandlerUpdate(null, null, false);
    }

    // Runs after the report write, before whichever request comes next. The view, camera and tab stay as they are.
    private void ClearResolvedHighlight(UIDocument uiDocument)
    {
        Document document = uiDocument.Document;
        if (!_review.TryTakePendingClear(document, out ElementId? viewId))
        {
            return;
        }

        _ = _overlayServer.ClearForDocument(document);
        // Kept: the focused document and view, so the next zoom does not reset the user's rotation.
        _lastFocus = null;
        _lastBaseOverlay = null;
        _lastPreviewSegments = null;
        // Shows the fix in its surroundings; the next zoom isolates again.
        LiftIsolation();
        try
        {
            if (viewId?.ToElementOrDefault(document) is View3D view)
            {
                TransactionHelper.CreateTransaction(document, "Убрать подсветку коллизии",
                    () => ClashElementColorizer.Clear(view));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Cosmetic: the request that follows must still run.
            _logger.LogWarning(ex, "The highlight of the resolved clash was not removed");
        }
        uiDocument.RefreshActiveView();
    }

    private static string Source(ClashElement item) => item.RevitPath ?? item.SourceModel ?? "неизвестная модель";

    // Element IDs overlap between models of similar size, so one hit proves little: the link is kept only when
    // at least half of the report's IDs are model elements in it; otherwise a same-named wrong model is rolled back.
    private static bool TryAddLink(Document document, string path, IReadOnlyCollection<long> ids)
    {
        int found = 0;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            bool added = LinkHelper.AddLink(document, path, "Подключить связь для коллизии", ValidateLink);
            if (added)
            {
                _logger.LogInformation("Link added {Path} in {ElapsedMs}ms: {Found}/{Count} report element(s) matched",
                    path, stopwatch.ElapsedMilliseconds, found, ids.Count);
            }
            return added;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogWarning(ex, "Link add rejected {Path} in {ElapsedMs}ms ({Count} element(s))",
                path, stopwatch.ElapsedMilliseconds, ids.Count);
            return false;
        }

        void ValidateLink(Document linkedDocument)
        {
            found = ids.Count(raw => ElementIdHelper.TryCreate(raw, out ElementId id)
                && id.ToElementOrDefault(linkedDocument) is { Category.CategoryType: CategoryType.Model } and not (ElementType or RevitLinkInstance));
            if (found * 2 < ids.Count)
            {
                throw new InvalidOperationException($"Revit link has {found} of {ids.Count} report model element(s): {string.Join(", ", ids.Take(10))}");
            }
        }
    }

    internal static string? TryGetLinkTypeName(Document document, RevitLinkInstance instance)
    {
        ElementId typeId = instance.GetTypeId();
        return typeId != ElementId.InvalidElementId
            && document.GetElement(typeId) is RevitLinkType linkType && linkType.IsValidObject
            ? linkType.Name
            : null;
    }

    private static List<LoadedLink> GetLoadedLinks(Document document)
    {
        var result = new List<LoadedLink>();
        foreach ((RevitLinkInstance instance, Document linkDocument) in LinkHelper.EnumerateLoadedLinks(document))
        {
            string linkName = ClashReportReader.GetExportModelName(linkDocument.Title) ?? linkDocument.Title;
            string? centralPath = FilePathHelper.TryGetCentralModelPath(linkDocument, _logger);
            string? typeName = TryGetLinkTypeName(document, instance);
            result.Add(new LoadedLink(instance, linkDocument, instance.GetTotalTransform(), linkName, linkDocument.PathName, centralPath, typeName));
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
