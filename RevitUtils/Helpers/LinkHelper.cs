using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    private const string Unknown = "?";
    private const double SamePointFeet = 0.003; // about 1 mm

    public static IReadOnlyList<Document> GetLoadedLinkDocuments(Document document) =>
        EnumerateLoadedLinks(document).Select(link => link.LinkedDocument).Distinct().ToList();

    public static IReadOnlyList<RevitLinkInstance> GetLoadedLinkInstances(Document document) =>
        EnumerateLoadedLinks(document).Select(link => link.Instance).ToList();

    /// <summary>Enumerate in the current Revit API context. Each placement is returned with its loaded document.</summary>
    public static IEnumerable<(RevitLinkInstance Instance, Document LinkedDocument)> EnumerateLoadedLinks(Document document)
    {
        using FilteredElementCollector collector = document.CollectElements().OfClass<RevitLinkInstance>().WhereElementIsNotElementType();
        foreach (RevitLinkInstance instance in collector.Cast<RevitLinkInstance>())
        {
            if (instance.GetLinkDocument() is { IsValidObject: true } linkDocument)
            {
                yield return (instance, linkDocument);
            }
        }
    }

    /// <summary>
    /// Checks the link a report names by path or model name against Manage Links (including nested and loaded links)
    /// and the disk, and loads it when it is listed but unloaded and its file exists. Must run outside a transaction.
    /// With <paramref name="topLevelOnly"/> a loaded nested copy does not stand for the link.
    /// </summary>
    public static LinkFileCheck EnsureLinkLoaded(Document document, string? reportPath, string? reportName, ILogger? logger = null, string? context = null, bool topLevelOnly = false)
    {
        List<(RevitLinkType? LinkType, LinkEntry Entry)> manageLinks = CollectManageLinks(document, logger);
        _ = manageLinks.RemoveAll(item => topLevelOnly && item.Entry.IsNested);
        List<LinkEntry> entries = manageLinks.Select(item => item.Entry).ToList();

        // shortcut: File.Exists on a dead network share can block for seconds; it runs only for links not found loaded.
        (LinkFileRules.Decision decision, int index) = LinkFileRules.Decide(entries, reportPath, reportName, File.Exists);
        string? linkPath = index >= 0 ? entries[index].Path : null;
        long elapsedMs = 0;
        LinkFileStatus status;
        if (decision == LinkFileRules.Decision.NeedsLoad)
        {
            var stopwatch = Stopwatch.StartNew();
            status = TryLoadLink(document, manageLinks[index].LinkType, linkPath, logger);
            elapsedMs = stopwatch.ElapsedMilliseconds;
        }
        else
        {
            status = decision switch
            {
                LinkFileRules.Decision.Loaded => LinkFileStatus.Loaded,
                LinkFileRules.Decision.PathMismatch => LinkFileStatus.PathMismatch,
                LinkFileRules.Decision.NotInProject => LinkFileStatus.NotInProject,
                LinkFileRules.Decision.FileNotFound => LinkFileStatus.FileNotFound,
                _ => LinkFileStatus.Unidentified,
            };
        }

        LogLinkCheck(logger, context, reportPath, reportName, entries, index, linkPath, status, elapsedMs);
        return new LinkFileCheck(status, linkPath);
    }

    /// <summary>The links of the building section of the document, loaded or not. See <see cref="LinkFileRules.SelectSectionLinks"/>.</summary>
    public static LinkEntry[] FindSectionLinks(Document document, ILogger? logger = null)
    {
        List<LinkEntry> links = CollectManageLinks(document, logger).ConvertAll(item => item.Entry);
        return LinkFileRules.SelectSectionLinks(links, document.Title);
    }

    /// <summary>
    /// Unloads all loaded top-level links not required by <paramref name="requiredLinks"/>.
    /// Must run outside a transaction.
    /// </summary>
    public static int UnloadUnneededLinks(
        Document document,
        IReadOnlyList<(string? ReportPath, string? ReportName)> requiredLinks,
        ILogger? logger = null,
        string? context = null)
    {
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return 0;
        }

        List<(RevitLinkType? LinkType, LinkEntry Entry)> manageLinks = CollectManageLinks(document, logger);
        List<LinkEntry> entries = manageLinks.Select(item => item.Entry).ToList();
        int[] toUnload = LinkFileRules.SelectLinksToUnload(entries, requiredLinks, index =>
            manageLinks[index].LinkType is { IsValidObject: true } type && type.GetRootId() is var rootId
                ? manageLinks.FindIndex(item => item.LinkType is { IsValidObject: true } root && root.Id == rootId)
                : -1);
        if (toUnload.Length == 0)
        {
            return 0;
        }

        // Snapshot before unloading because Unload / UnloadLocally regenerates the document.
        var targets = toUnload
            .Where(i => manageLinks[i].LinkType is { IsValidObject: true })
            .Select(i => (manageLinks[i].LinkType!.Id, entries[i].TypeName ?? entries[i].Name, entries[i].Path))
            .ToArray();

        bool preferLocalUnload = IsLocalWorksharedModel(document, logger);
        int unloaded = 0;
        foreach ((ElementId id, string name, string? path) in targets)
        {
            if (document.GetElement(id) is not RevitLinkType linkType
                || !linkType.IsValidObject
                || !RevitLinkType.IsLoaded(document, id))
            {
                continue;
            }

            if (TryUnloadLink(linkType, name, path, preferLocalUnload, logger, context))
            {
                unloaded++;
            }
        }

        return unloaded;
    }

    private static bool IsLocalWorksharedModel(Document document, ILogger? logger)
    {
        if (!document.IsWorkshared || document.IsDetached)
        {
            return false;
        }

        string? centralPath = FilePathHelper.TryGetCentralModelPath(document, logger);
        return string.IsNullOrWhiteSpace(centralPath)
            || string.IsNullOrWhiteSpace(document.PathName)
            || !LinkFileRules.SamePath(document.PathName, centralPath!);
    }

    private static bool TryUnloadLink(
        RevitLinkType linkType,
        string name,
        string? path,
        bool preferLocalUnload,
        ILogger? logger,
        string? context)
    {
        var stopwatch = Stopwatch.StartNew();
        string ctx = context ?? "-";
        try
        {
            if (preferLocalUnload)
            {
                try
                {
                    if (linkType.UnloadLocally(null))
                    {
                        logger?.LogInformation("Link unload [{Context}] {Link} -> UnloadedLocally in {ElapsedMs}ms (path={Path})",
                            ctx, name, stopwatch.ElapsedMilliseconds, path ?? "-");
                        return true;
                    }

                    logger?.LogWarning("Link unload [{Context}] {Link} -> UnloadLocally returned false in {ElapsedMs}ms (path={Path})",
                        ctx, name, stopwatch.ElapsedMilliseconds, path ?? "-");
                    return false;
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
                {
                    logger?.LogInformation(ex, "Link unload [{Context}] {Link} could not unload locally; falling back to Unload",
                        ctx, name);
                }
            }

            linkType.Unload(null);
            logger?.LogInformation("Link unload [{Context}] {Link} -> Unloaded in {ElapsedMs}ms (path={Path})",
                ctx, name, stopwatch.ElapsedMilliseconds, path ?? "-");
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "Link unload [{Context}] {Link} failed in {ElapsedMs}ms (path={Path})",
                ctx, name, stopwatch.ElapsedMilliseconds, path ?? "-");
            return false;
        }
    }

    private static void LogLinkCheck(ILogger? logger, string? context, string? reportPath, string? reportName, IReadOnlyList<LinkEntry> entries, int index, string? linkPath, LinkFileStatus status, long elapsedMs)
    {
        if (logger is null)
        {
            return;
        }

        string ctx = context ?? "-";
        string target = !string.IsNullOrWhiteSpace(reportPath) ? reportPath! : (!string.IsNullOrWhiteSpace(reportName) ? reportName! : "-");
        if (index >= 0)
        {
            string matched = FormatEntry(entries[index]);
            if (status == LinkFileStatus.Loaded)
            {
                logger.LogInformation("Link check [{Context}] {Target} -> Loaded (match={Match}, path={Path})",
                    ctx, target, matched, linkPath ?? "-");
            }
            else if (status == LinkFileStatus.LoadedNow)
            {
                logger.LogInformation("Link check [{Context}] {Target} -> LoadedNow in {ElapsedMs}ms (match={Match}, path={Path})",
                    ctx, target, elapsedMs, matched, linkPath ?? "-");
            }
            else
            {
                logger.LogWarning("Link check [{Context}] {Target} -> {Status} (match={Match}, path={Path})",
                    ctx, target, status, matched, linkPath ?? "-");
            }
            return;
        }

        string existing = entries.Count == 0 ? "none" : string.Join(", ", entries.Select(FormatEntry));
        if (status == LinkFileStatus.NotInProject)
        {
            logger.LogInformation("Link check [{Context}] {Target} -> NotInProject (manageLinks={Count}: {ManageLinks})",
                ctx, target, entries.Count, existing);
        }
        else
        {
            logger.LogWarning("Link check [{Context}] {Target} -> {Status} (manageLinks={Count}: {ManageLinks})",
                ctx, target, status, entries.Count, existing);
        }
    }

    private static string FormatEntry(LinkEntry entry) =>
        $"{entry.TypeName ?? entry.Name}[{(entry.IsLoaded ? 'L' : 'U')}{(entry.IsNested ? ",N" : "")}]";

    /// <summary>
    /// Adds an RVT link at shared coordinates and validates its loaded document before committing.
    /// Rejects a detached copy, and a link that already has a match in Manage Links.
    /// Call outside a transaction. Validation must throw to reject the link and roll back the transaction.
    /// </summary>
    public static bool AddLink(Document document, string path, string transactionName, Action<Document> validate)
    {
        if (LinkFileRules.IsDetachedCopy(path))
        {
            throw new InvalidOperationException($"Revit link '{LinkFileRules.GetModelName(path)}' is a detached copy.");
        }

        List<LinkEntry> existing = CollectManageLinks(document, logger: null).Select(item => item.Entry).ToList();
        if (LinkFileRules.HasMatchingLink(existing, path))
        {
            throw new InvalidOperationException($"Revit link '{LinkFileRules.GetModelName(path)}' already exists in Manage Links.");
        }

        return TransactionHelper.CreateTransaction(document, transactionName, () =>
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

            validate(linkedDocument);
        }, rollbackOnError: true);
    }

    /// <summary>
    /// Deletes detached copies and same-name duplicates among top-level links, and repeated placements of one link.
    /// Among duplicates the one from <paramref name="preferredPaths"/> stays, otherwise a loaded one.
    /// Other links stay, loaded or not. Must run outside a transaction.
    /// Returns how many link types (nested ones included) and repeated placements are gone.
    /// </summary>
    public static int RemoveDetachedAndDuplicateLinks(Document document, ILogger? logger = null, IReadOnlyCollection<string>? preferredPaths = null)
    {
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return 0;
        }

        int removed = 0;
        bool committed = TransactionHelper.CreateTransaction(document, "Удалить лишние связи", () =>
        {
            int before = CountLinks(document);
            _ = DeleteDetachedAndDuplicates(document, logger, preferredPaths);
            removed = before - CountLinks(document) + DeleteRepeatedPlacements(document, logger);
        }, logger, rollbackOnError: true);
        return committed ? removed : 0;
    }

    /// <summary>
    /// Switches relative top-level links to the absolute path type, so Manage Links shows the full path.
    /// Server and external resource links stay as they are, as do links another user owns.
    /// Must run outside a transaction. Returns how many changed.
    /// </summary>
    public static int SetAbsoluteLinkPaths(Document document, ILogger? logger = null)
    {
        if (document.IsReadOnly || document.IsFamilyDocument)
        {
            return 0;
        }

        int changed = 0;
        bool committed = TransactionHelper.CreateTransaction(document, "Абсолютные пути связей", () =>
        {
            using FilteredElementCollector collector = document.CollectElements().OfClass<RevitLinkType>();
            foreach (RevitLinkType linkType in collector.Cast<RevitLinkType>().Where(type => !type.IsNestedLink).ToList())
            {
                try
                {
                    // External resource (cloud) links have no path type: reading it throws.
                    if (!linkType.IsExternalFileReference() || linkType.PathType != PathType.Relative)
                    {
                        continue;
                    }

                    // One link owned by a colleague would fail the commit and roll back all the others.
                    if (document.IsWorkshared
                        && WorksharingUtils.GetCheckoutStatus(document, linkType.Id) == CheckoutStatus.OwnedByOtherUser)
                    {
                        logger?.LogInformation("Link {LinkName} keeps its path type: owned by another user", SafeLinkName(linkType));
                        continue;
                    }

                    linkType.PathType = PathType.Absolute;
                    changed++;
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException ex)
                {
                    logger?.LogWarning(ex, "Link {LinkName} keeps its path type", SafeLinkName(linkType));
                }
            }
        }, logger, rollbackOnError: true);
        return committed ? changed : 0;
    }

    private static List<(RevitLinkType? LinkType, LinkEntry Entry)> CollectManageLinks(Document document, ILogger? logger)
    {
        var loadedDocsByTypeId = new Dictionary<ElementId, Document>();
        foreach ((RevitLinkInstance instance, Document linkDocument) in EnumerateLoadedLinks(document))
        {
            ElementId typeId = instance.GetTypeId();
            if (typeId != ElementId.InvalidElementId && !loadedDocsByTypeId.ContainsKey(typeId))
            {
                loadedDocsByTypeId.Add(typeId, linkDocument);
            }
        }

        var result = new List<(RevitLinkType? LinkType, LinkEntry Entry)>();
        var visitedTypeIds = new HashSet<ElementId>();
        using (FilteredElementCollector collector = document.CollectElements().OfClass<RevitLinkType>())
        {
            foreach (RevitLinkType linkType in collector.Cast<RevitLinkType>().Where(type => type.IsValidObject))
            {
                _ = visitedTypeIds.Add(linkType.Id);
                string? externalPath = TryReadLinkPath(linkType);
                bool hasLoadedDoc = loadedDocsByTypeId.TryGetValue(linkType.Id, out Document? loadedDoc);
                bool isLoaded = hasLoadedDoc || RevitLinkType.IsLoaded(document, linkType.Id);
                string? docPath = hasLoadedDoc && !string.IsNullOrWhiteSpace(loadedDoc!.PathName) ? loadedDoc.PathName : null;
                string? path = externalPath ?? docPath;
                string? centralPath = hasLoadedDoc ? FilePathHelper.TryGetCentralModelPath(loadedDoc!, logger) : null;
                string name = hasLoadedDoc && !string.IsNullOrWhiteSpace(loadedDoc!.Title)
                    ? loadedDoc.Title
                    : (path ?? linkType.Name);

                result.Add((linkType, new LinkEntry(path, name, isLoaded)
                {
                    TypeName = linkType.Name,
                    DocumentPath = docPath,
                    CentralPath = centralPath,
                    IsNested = linkType.IsNestedLink,
                }));
            }
        }

        foreach (KeyValuePair<ElementId, Document> pair in loadedDocsByTypeId)
        {
            if (visitedTypeIds.Contains(pair.Key))
            {
                continue;
            }

            Document loadedDoc = pair.Value;
            string? docPath = !string.IsNullOrWhiteSpace(loadedDoc.PathName) ? loadedDoc.PathName : null;
            string? centralPath = FilePathHelper.TryGetCentralModelPath(loadedDoc, logger);
            string name = !string.IsNullOrWhiteSpace(loadedDoc.Title) ? loadedDoc.Title : (docPath ?? Unknown);
            result.Add((null, new LinkEntry(docPath, name, true)
            {
                DocumentPath = docPath,
                CentralPath = centralPath,
                IsNested = true,
            }));
        }

        return result;
    }

    private static string? TryReadLinkPath(RevitLinkType linkType)
    {
        if (!linkType.IsValidObject)
        {
            return null;
        }

        try
        {
            if (!linkType.IsExternalFileReference()
                || !TryGetExternalFileReference(linkType, out ExternalFileReference? reference)
                || reference is null)
            {
                return null;
            }

            using (reference)
            {
                return TryReadPath(reference);
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return null;
        }
    }

    private static LinkFileStatus TryLoadLink(Document document, RevitLinkType? linkType, string? path, ILogger? logger)
    {
        if (linkType is null || !linkType.IsValidObject)
        {
            return LinkFileStatus.LoadFailed;
        }

        if (!linkType.IsNestedLink)
        {
            return TryLoad(linkType, path, logger);
        }

        ElementId linkTypeId = linkType.Id;
        ElementId rootId = linkType.GetRootId();
        if (rootId == ElementId.InvalidElementId || document.GetElement(rootId) is not RevitLinkType rootType || !rootType.IsValidObject)
        {
            logger?.LogWarning("Nested link {LinkName} has no valid root link to load", SafeLinkName(linkType));
            return LinkFileStatus.LoadFailed;
        }

        if (RevitLinkType.IsLoaded(document, rootId))
        {
            logger?.LogWarning("Nested link {LinkName} is unloaded while parent link {RootName} is already loaded",
                SafeLinkName(linkType), SafeLinkName(rootType));
            return LinkFileStatus.LoadFailed;
        }

        logger?.LogInformation("Loading parent link {RootName} for nested link {LinkName}",
            SafeLinkName(rootType), SafeLinkName(linkType));
        _ = TryLoad(rootType, TryReadLinkPath(rootType), logger);
        return document.GetElement(linkTypeId) is RevitLinkType { IsValidObject: true } && RevitLinkType.IsLoaded(document, linkTypeId)
            ? LinkFileStatus.LoadedNow
            : LinkFileStatus.LoadFailed;
    }

    private static LinkFileStatus TryLoad(RevitLinkType linkType, string? path, ILogger? logger)
    {
        try
        {
            if (linkType.LocallyUnloaded)
            {
                LinkedFileStatus reverted = linkType.RevertLocalUnloadStatus();
                if (reverted == LinkedFileStatus.Loaded)
                {
                    return LinkFileStatus.LoadedNow;
                }
            }

            LinkLoadResult result = linkType.Load();
            if (LinkLoadResult.IsCodeSuccess(result.LoadResult))
            {
                return LinkFileStatus.LoadedNow;
            }
            logger?.LogWarning("Link {Path} did not load: {Result}", path ?? SafeLinkName(linkType), result.LoadResult);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "Link {Path} could not be loaded", path ?? SafeLinkName(linkType));
        }
        return LinkFileStatus.LoadFailed;
    }

    private static string? TryReadPath(ExternalFileReference reference)
    {
        string path = Safe(() => ResolvedPath(reference));
        return path == Unknown || path.Length == 0 ? null : path;
    }

    public static IReadOnlyList<string> ManageDocumentLinks(Document doc, string activeSection, ILogger? logger = null)
    {
        var warnings = new List<string>();
        int before = 0;
        int after = 0;

        // Revit loads links itself on open; links it could not load are deleted below.
        bool committed = TransactionHelper.CreateTransaction(doc, "CheckLinks", () =>
        {
            before = CountLinks(doc);
            IReadOnlyList<ElementId> uniqueLinkIds = DeleteDetachedAndDuplicates(doc, logger);

            foreach (ElementId linkId in uniqueLinkIds)
            {
                if (doc.GetElement(linkId) is not RevitLinkType linkType || !linkType.IsValidObject)
                {
                    logger?.LogWarning("Link skipped: Id={ElementId} | not a valid RevitLinkType", linkId);
                    continue;
                }

                if (activeSection == "STR")
                {
                    HandleStrSectionLink(doc, linkType, activeSection, warnings, logger);
                }
                else
                {
                    HandleUnloadedLink(doc, linkType, activeSection, logger);
                }
            }

            _ = DeleteRepeatedPlacements(doc, logger);
            after = CountLinks(doc);
        }, logger);

        if (!committed)
        {
            throw new InvalidOperationException("CheckLinks transaction failed to start");
        }

        logger?.LogInformation("Links [{Section}]: {Before} -> {After}", activeSection, before, after);

        return warnings;
    }


    private static void HandleStrSectionLink(Document doc, RevitLinkType linkType, string activeSection, List<string> warnings, ILogger? logger)
    {
        LinkState link;

        if (!TryGetExternalFileReference(linkType, out ExternalFileReference? externalFileReference))
        {
            link = new LinkState(false, LinkReferenceState.Invalid, string.Empty);
        }
        else if (externalFileReference is null)
        {
            link = new LinkState(false, LinkReferenceState.Missing, string.Empty);
        }
        else
        {
            string sectionName = GetSection(externalFileReference);
            bool isLoaded = RevitLinkType.IsLoaded(doc, linkType.Id);
            link = new LinkState(isLoaded, LinkReferenceState.Available, sectionName);
        }

        LinkRuleResult result = LinkRules.ApplyLinkRule(activeSection, link,
            (removalReason, reason) => DeleteLinkForRule(doc, linkType, removalReason, reason, logger));

        if (result.KeepReason is not null)
        {
            LogKept(logger, linkType, result.KeepReason);
        }

        if (result.Warning is not null)
        {
            warnings.Add(result.Warning);
        }
    }


    private static string GetSection(ExternalFileReference reference)
    {
        _ = DirectoryLocator.GetBaseDirectory(ResolvedPath(reference), out string sectionName, out _);
        return sectionName;
    }


    private static string ResolvedPath(ExternalFileReference reference) =>
        ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetAbsolutePath());


    private static int CountLinks(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).GetElementCount();


    private static void LogKept(ILogger? logger, RevitLinkType linkType, string reason) =>
        logger?.LogInformation("Link kept: {LinkName} | {Reason}", SafeLinkName(linkType), reason);


    // "NotFound: B:\..." — status and resolved path explain why a link did not load.
    private static string DescribePath(ExternalFileReference reference)
    {
        string resolved = Safe(() => ResolvedPath(reference));
        string status = Safe(() => reference.GetLinkedFileStatus());

        return $"{status}: {resolved}";
    }


    // Logging must never break the check: any failure to describe a link degrades to "?".
    private static string Safe(Func<object> get)
    {
        try
        {
            return get().ToString() ?? Unknown;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return Unknown;
        }
    }


    private static string SafeLinkPath(RevitLinkType linkType) =>
        TryGetExternalFileReference(linkType, out ExternalFileReference? reference) && reference is not null
            ? DescribePath(reference)
            : Unknown;


    private static bool TryGetExternalFileReference(RevitLinkType linkType, out ExternalFileReference? reference)
    {
        reference = null;

        if (!linkType.IsValidObject)
        {
            return false;
        }

        try
        {
            reference = linkType.GetExternalFileReference();
            return true;
        }
        catch (Autodesk.Revit.Exceptions.InvalidObjectException)
        {
            return false;
        }
        catch (Exception ex) when (IsInvalidElementException(ex))
        {
            return false;
        }
    }


    private static bool IsInvalidElementException(Exception ex)
    {
        string message = ex.Message ?? string.Empty;
        return message.Contains("referenced object is not valid", StringComparison.OrdinalIgnoreCase)
            || message.Contains("is not a valid object", StringComparison.OrdinalIgnoreCase);
    }


    private static LinkDeleteResult DeleteLinkForRule(Document doc, RevitLinkType linkType, LinkRemovalReason removalReason, string reason, ILogger? logger)
    {
        if (removalReason != LinkRemovalReason.Invalid)
        {
            bool deleted = TryDeleteLink(doc, linkType, reason, logger);
            return new LinkDeleteResult(deleted, string.Empty);
        }

        string name = SafeLinkName(linkType);

        if (!linkType.IsValidObject)
        {
            logger?.LogWarning("Link NOT removed: {LinkName} | object already invalid", name);
            return new LinkDeleteResult(false, name);
        }

        bool succeeded = TryDeleteLink(doc, linkType, reason, logger, LogLevel.Warning);
        return new LinkDeleteResult(succeeded, name);
    }


    private static string SafeLinkName(RevitLinkType linkType)
    {
        try
        {
            return linkType.IsValidObject ? linkType.Name : $"Id={linkType.Id}";
        }
        catch (Exception)
        {
            return $"Id={linkType.Id}";
        }
    }


    private static IReadOnlyList<ElementId> DeleteDetachedAndDuplicates(Document doc, ILogger? logger, IReadOnlyCollection<string>? preferredPaths = null)
    {
        // Ids only: deleting a link also removes its nested types, so a held element can turn invalid.
        // Nested links belong to their parent: they are not candidates and must not displace a top-level link.
        ILookup<bool, ElementId> links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType))
            .Cast<RevitLinkType>()
            .ToLookup(type => type.IsNestedLink, type => type.Id);

        List<ElementId> allIds = [.. links[false]];
        _ = allIds.RemoveAll(id => doc.GetElement(id) is RevitLinkType link
            && LinkFileRules.IsDetachedCopy(link.Name)
            && TryDeleteLink(doc, link, "detached copy", logger));

        // First of its name, so it becomes the keeper; counted as loaded, so a loaded duplicate does not replace it.
        // Matched as Decide matches a link to a path, the loaded document and its central model included.
        HashSet<ElementId> preferredIds = preferredPaths is not { Count: > 0 } ? [] : [.. CollectManageLinks(doc, logger)
            .Where(item => item.LinkType is not null && preferredPaths.Any(path => LinkFileRules.MatchesPath(item.Entry, path)))
            .Select(item => item.LinkType!.Id)];
        // Reports of one model may name two folders: of two preferred links the loaded one goes first.
        allIds = [.. allIds.OrderByDescending(preferredIds.Contains)
            .ThenByDescending(id => preferredIds.Contains(id) && RevitLinkType.IsLoaded(doc, id))];

        string? ReadValidName(int index)
        {
            ElementId linkId = allIds[index];

            if (doc.GetElement(linkId) is not RevitLinkType link || !link.IsValidObject)
            {
                logger?.LogWarning("Link skipped: Id={ElementId} | not a valid RevitLinkType (dedupe)", linkId);
                return null;
            }

            return link.Name;
        }

        bool TryDelete(int index, LinkRemovalReason removalReason)
        {
            if (doc.GetElement(allIds[index]) is not RevitLinkType link)
            {
                return false;
            }

            string reason = removalReason == LinkRemovalReason.ReplacedByLoadedCopy
                ? "duplicate name, replaced by loaded copy"
                : "duplicate name";
            return TryDeleteLink(doc, link, reason, logger);
        }

        IReadOnlyList<int> keeperIndices = LinkRules.SelectKeepers(allIds.Count, ReadValidName,
            index => preferredIds.Contains(allIds[index]) || RevitLinkType.IsLoaded(doc, allIds[index]), TryDelete);
        return [.. keeperIndices.Select(index => allIds[index]), .. links[true].Where(id => doc.GetElement(id) is not null)];
    }


    // One link placed twice at one point. Grouped, then pinned placements are kept first.
    // Unloaded links are skipped: their placement cannot be trusted to tell copies apart.
    private static int DeleteRepeatedPlacements(Document doc, ILogger? logger)
    {
        var placements = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance))
            .Cast<RevitLinkInstance>()
            .Where(instance => doc.GetElement(instance.GetTypeId()) is RevitLinkType { IsNestedLink: false } type
                && RevitLinkType.IsLoaded(doc, type.Id))
            .OrderByDescending(instance => instance.GroupId != ElementId.InvalidElementId)
            .ThenByDescending(instance => instance.Pinned)
            .Select(instance => (
                instance.Id,
                instance.Name,
                TypeId: instance.GetTypeId(),
                OptionId: instance.DesignOption?.Id,
                IsGrouped: instance.GroupId != ElementId.InvalidElementId,
                Transform: instance.GetTotalTransform()))
            .ToList();

        var repeats = LinkRules.SelectRepeats(placements, (kept, next) => kept.TypeId == next.TypeId
            && Equals(kept.OptionId, next.OptionId)
            && kept.Transform.Origin.DistanceTo(next.Transform.Origin) < SamePointFeet
            && kept.Transform.BasisX.IsAlmostEqualTo(next.Transform.BasisX)
            && kept.Transform.BasisY.IsAlmostEqualTo(next.Transform.BasisY)
            && kept.Transform.BasisZ.IsAlmostEqualTo(next.Transform.BasisZ));

        int removed = 0;
        foreach (var repeat in repeats)
        {
            // Deleting a group member would change the group.
            if (repeat.IsGrouped)
            {
                logger?.LogWarning("Link placement NOT removed: {LinkName} | Id={ElementId} | repeated, but in a group", repeat.Name, repeat.Id);
                continue;
            }

            try
            {
                _ = doc.Delete(repeat.Id);
                removed++;
                logger?.LogInformation("Link placement removed: {LinkName} | Id={ElementId} | same point as another", repeat.Name, repeat.Id);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger?.LogError(ex, "Link placement NOT removed: {LinkName} | Id={ElementId}", repeat.Name, repeat.Id);
            }
        }

        return removed;
    }


    private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, string activeSection, ILogger? logger)
    {
        bool isLoaded = RevitLinkType.IsLoaded(doc, linkType.Id);
        var link = new LinkState(isLoaded, LinkReferenceState.NotRead, string.Empty);
        LinkRuleResult result = LinkRules.ApplyLinkRule(activeSection, link,
            (removalReason, reason) => DeleteLinkForRule(doc, linkType, removalReason, reason, logger));

        if (result.KeepReason is not null)
        {
            LogKept(logger, linkType, result.KeepReason);
        }
    }


    private static bool TryDeleteLink(Document doc, RevitLinkType linkType, string reason, ILogger? logger, LogLevel level = LogLevel.Information)
    {
        // Describe the link first: the element is gone after Delete.
        string name = SafeLinkName(linkType);
        string path = SafeLinkPath(linkType);
        int deleted;

        try
        {
            deleted = doc.Delete(linkType.Id).Count;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Link NOT removed: {LinkName} | {Reason} | {Path}", name, reason, path);
            return false;
        }

        if (deleted == 0)
        {
            logger?.LogWarning("Link NOT removed: {LinkName} | {Reason} | {Path} | nothing deleted", name, reason, path);
            return false;
        }

        logger?.Log(level, "Link removed: {LinkName} | {Reason} | {Path}", name, reason, path);
        return true;
    }
}
