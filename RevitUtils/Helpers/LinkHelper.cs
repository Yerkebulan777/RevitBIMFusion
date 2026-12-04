using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using System.IO;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    private const string Unknown = "?";

    public static IReadOnlyList<Document> GetLoadedLinkDocuments(Document document)
    {
        var linkDocuments = new List<Document>();
        var seenDocuments = new HashSet<Document>();
        using FilteredElementCollector collector = document.CollectElements().OfClass<RevitLinkInstance>().WhereElementIsNotElementType();
        foreach (RevitLinkInstance instance in collector.Cast<RevitLinkInstance>())
        {
            Document? linkDocument = instance.GetLinkDocument();
            if (linkDocument is not null && linkDocument.IsValidObject && seenDocuments.Add(linkDocument))
            {
                linkDocuments.Add(linkDocument);
            }
        }

        return linkDocuments;
    }

    public static IReadOnlyList<RevitLinkInstance> GetLoadedLinkInstances(Document document)
    {
        var instances = new List<RevitLinkInstance>();
        using FilteredElementCollector collector = document.CollectElements().OfClass<RevitLinkInstance>().WhereElementIsNotElementType();
        foreach (RevitLinkInstance instance in collector.Cast<RevitLinkInstance>())
        {
            Document? linkDocument = instance.GetLinkDocument();
            if (linkDocument is not null && linkDocument.IsValidObject)
            {
                instances.Add(instance);
            }
        }

        return instances;
    }

    /// <summary>
    /// Checks the link a report names by path or model name against Manage Links and the disk,
    /// and loads it when it is listed but unloaded and its file exists. Must run outside a transaction.
    /// </summary>
    public static LinkFileCheck EnsureLinkLoaded(Document document, string? reportPath, string? reportName, ILogger? logger = null, string? context = null)
    {
        var linkTypes = new List<RevitLinkType>();
        var entries = new List<LinkEntry>();
        using (FilteredElementCollector collector = document.CollectElements().OfClass<RevitLinkType>())
        {
            // Nested links load only with their parent and never show as top-level link documents.
            foreach (RevitLinkType linkType in collector.Cast<RevitLinkType>().Where(type => type.IsValidObject && !type.IsNestedLink))
            {
                string? path = TryGetExternalFileReference(linkType, out ExternalFileReference? reference) && reference is not null
                    ? TryReadPath(reference)
                    : null;
                linkTypes.Add(linkType);
                entries.Add(new LinkEntry(path, path ?? linkType.Name, RevitLinkType.IsLoaded(document, linkType.Id)));
            }
        }

        // shortcut: File.Exists on a dead network share can block for seconds; it runs only for links not found loaded.
        (LinkFileRules.Decision decision, int index) = LinkFileRules.Decide(entries, reportPath, reportName, File.Exists);
        string? linkPath = index >= 0 ? entries[index].Path : null;
        LinkFileStatus status = decision switch
        {
            LinkFileRules.Decision.Loaded => LinkFileStatus.Loaded,
            LinkFileRules.Decision.NeedsLoad => TryLoad(linkTypes[index], linkPath, logger),
            LinkFileRules.Decision.PathMismatch => LinkFileStatus.PathMismatch,
            LinkFileRules.Decision.NotInProject => LinkFileStatus.NotInProject,
            LinkFileRules.Decision.FileNotFound => LinkFileStatus.FileNotFound,
            _ => LinkFileStatus.Unidentified,
        };
        logger?.LogInformation("Link check {Context}: report {ReportPath} / {ReportName} -> {Status} ({LinkPath})",
            context ?? "-", reportPath ?? "-", reportName ?? "-", status, linkPath ?? "-");
        return new LinkFileCheck(status, linkPath);
    }

    /// <summary>
    /// Adds an RVT link at shared coordinates and validates its loaded document before committing.
    /// Call outside a transaction. Validation must throw to reject the link and roll back the transaction.
    /// </summary>
    public static bool AddLink(Document document, string path, string transactionName, Action<Document> validate)
    {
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

    private static LinkFileStatus TryLoad(RevitLinkType linkType, string? path, ILogger? logger)
    {
        try
        {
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
            IReadOnlyList<ElementId> uniqueLinkIds = DeduplicateLinksByName(doc, logger);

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


    private static IReadOnlyList<ElementId> DeduplicateLinksByName(Document doc, ILogger? logger)
    {
        List<ElementId> allIds = [.. new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).ToElementIds()];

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
            index => RevitLinkType.IsLoaded(doc, allIds[index]), TryDelete);
        return [.. keeperIndices.Select(index => allIds[index])];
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
