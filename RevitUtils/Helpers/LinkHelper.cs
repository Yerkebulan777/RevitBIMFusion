using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;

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
