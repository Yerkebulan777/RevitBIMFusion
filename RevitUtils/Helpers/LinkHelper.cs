using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    private const string Unknown = "?";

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
                    HandleStrSectionLink(doc, linkType, warnings, logger);
                }
                else
                {
                    HandleUnloadedLink(doc, linkType, warnings, logger);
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


    private static void HandleStrSectionLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)
    {
        if (!TryGetExternalFileReference(linkType, out ExternalFileReference? externalFileReference))
        {
            RemoveInvalidLink(doc, linkType, warnings, logger);
            return;
        }

        if (externalFileReference is null)
        {
            LogKept(logger, linkType, "no file reference object");
            return;
        }

        string sectionName = GetSection(externalFileReference);

        bool isLoaded = RevitLinkType.IsLoaded(doc, linkType.Id);

        if (!sectionName.Equals("ELE"))
        {
            string reason = isLoaded ? $"loaded, section {sectionName} (STR keeps ELE only)" : $"not loaded, section {sectionName}";
            _ = TryDeleteLink(doc, linkType, reason, logger);
            return;
        }

        if (!isLoaded)
        {
            DeleteUnloadedLink(doc, linkType, $"not loaded, section {sectionName}", warnings, logger);
            return;
        }

        LogKept(logger, linkType, $"loaded, section {sectionName}");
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


    private static void RemoveInvalidLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)
    {
        string name = SafeLinkName(linkType);

        if (!linkType.IsValidObject)
        {
            logger?.LogWarning("Link NOT removed: {LinkName} | object already invalid", name);
        }
        else if (TryDeleteLink(doc, linkType, "invalid link, no file reference", logger, LogLevel.Warning))
        {
            warnings.Add($"Удалена недействительная связь '{name}'");
            return;
        }

        warnings.Add($"Недействительная связь '{name}' — удалить не удалось");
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

        Dictionary<string, ElementId> keepersByName = new(10);

        foreach (ElementId linkId in allIds)
        {
            if (doc.GetElement(linkId) is not RevitLinkType link || !link.IsValidObject)
            {
                logger?.LogWarning("Link skipped: Id={ElementId} | not a valid RevitLinkType (dedupe)", linkId);
                continue;
            }

            string name = link.Name;

            if (keepersByName.TryGetValue(name, out ElementId? keeperId))
            {
                bool isLinkLoaded = RevitLinkType.IsLoaded(doc, linkId);
                bool isKeeperLoaded = RevitLinkType.IsLoaded(doc, keeperId);

                if (isLinkLoaded && !isKeeperLoaded)
                {
                    if (doc.GetElement(keeperId) is RevitLinkType keeper
                        && TryDeleteLink(doc, keeper, "duplicate name, replaced by loaded copy", logger))
                    {
                        keepersByName[name] = linkId;
                    }
                }
                else
                {
                    _ = TryDeleteLink(doc, link, "duplicate name", logger);
                }

                continue;
            }

            keepersByName[name] = linkId;
        }

        return [.. keepersByName.Values];
    }


    private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)
    {
        if (RevitLinkType.IsLoaded(doc, linkType.Id))
        {
            LogKept(logger, linkType, "loaded");
            return;
        }

        DeleteUnloadedLink(doc, linkType, "not loaded", warnings, logger);
    }


    // A link Revit could not load means missing underlays in the export: the result must say so, not only the log.
    private static void DeleteUnloadedLink(Document doc, RevitLinkType linkType, string reason, List<string> warnings, ILogger? logger)
    {
        string name = SafeLinkName(linkType);
        string path = SafeLinkPath(linkType);

        if (TryDeleteLink(doc, linkType, reason, logger))
        {
            warnings.Add($"Удалена незагруженная связь '{name}' ({path})");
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
