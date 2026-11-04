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

        LoadUnloadedLinks(doc, activeSection, logger);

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
                    HandleUnloadedLink(doc, linkType, logger);
                }

                if (doc.GetElement(linkId) is RevitLinkType { IsValidObject: true } keptLink)
                {
                    MakeAbsolute(keptLink, logger);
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

        ModelPath modelPath = externalFileReference.GetAbsolutePath();
        string linkPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
        string path = DirectoryLocator.GetBaseDirectory(linkPath, out string sectionName, out _);
        logger?.LogDebug("Get link section by path: {Path} -> {SectionName} ", path, sectionName);

        bool isLoaded = RevitLinkType.IsLoaded(doc, linkType.Id);

        if (!isLoaded || !sectionName.Equals("ELE"))
        {
            string reason = isLoaded ? $"loaded, section {sectionName} (STR keeps ELE only)" : $"not loaded, section {sectionName}";
            _ = TryDeleteLink(doc, linkType, reason, logger);
            return;
        }

        LogKept(logger, linkType, $"loaded, section {sectionName}");
    }


    // Outside the transaction; STR keeps ELE links only, so other sections are not worth loading there.
    private static void LoadUnloadedLinks(Document doc, string activeSection, ILogger? logger)
    {
        List<RevitLinkType> unloaded = [.. new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>()
            .Where(link => link.IsValidObject && !RevitLinkType.IsLoaded(doc, link.Id))];

        foreach (RevitLinkType linkType in unloaded)
        {
            if (activeSection == "STR" && !IsEleLink(linkType))
            {
                continue;
            }

            try
            {
                LinkLoadResult result = linkType.Load();
                string exists = result.LoadResult == LinkLoadResultType.LinkLoaded ? string.Empty : $" (exists={LinkFileExists(linkType)})";
                logger?.LogInformation("Link load: {LinkName} -> {Result}{Exists}", SafeLinkName(linkType), result.LoadResult, exists);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger?.LogWarning("Link load: {LinkName} -> error: {Message}", SafeLinkName(linkType), ex.Message);
            }
        }
    }


    // File.Exists from the Revit process: False means it cannot see the path (e.g. an unmapped drive letter).
    private static string LinkFileExists(RevitLinkType linkType) =>
        TryGetExternalFileReference(linkType, out ExternalFileReference? reference) && reference is not null
            ? Safe(() => File.Exists(ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetAbsolutePath())))
            : Unknown;


    private static bool IsEleLink(RevitLinkType linkType)
    {
        if (!TryGetExternalFileReference(linkType, out ExternalFileReference? reference) || reference is null)
        {
            return false;
        }

        string linkPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetAbsolutePath());
        _ = DirectoryLocator.GetBaseDirectory(linkPath, out string sectionName, out _);
        return sectionName.Equals("ELE");
    }


    // The detached copy is saved to %TEMP%, where relative link paths no longer resolve.
    private static void MakeAbsolute(RevitLinkType linkType, ILogger? logger)
    {
        try
        {
            if (linkType.PathType == PathType.Relative)
            {
                linkType.PathType = PathType.Absolute;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "Link path type not changed: {LinkName} (Id={ElementId})", SafeLinkName(linkType), linkType.Id);
        }
    }


    private static int CountLinks(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).GetElementCount();


    private static void LogKept(ILogger? logger, RevitLinkType linkType, string reason) =>
        logger?.LogInformation("Link kept: {LinkName} (Id={ElementId}) | {Reason} | {Path}", SafeLinkName(linkType), linkType.Id, reason, SafeLinkPath(linkType));


    // "[Relative, NotFound] stored=... resolved=..." — path type and status explain why a link did not load.
    private static string DescribePath(ExternalFileReference reference)
    {
        string stored = Safe(() => ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetPath()));
        string resolved = Safe(() => ModelPathUtils.ConvertModelPathToUserVisiblePath(reference.GetAbsolutePath()));
        string type = Safe(() => reference.PathType);
        string status = Safe(() => reference.GetLinkedFileStatus());

        return stored == resolved
            ? $"[{type}, {status}] {resolved}"
            : $"[{type}, {status}] stored={stored} resolved={resolved}";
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
                else if (TryDeleteLink(doc, link, "duplicate name", logger))
                {
                    continue;
                }

                continue;
            }

            keepersByName[name] = linkId;
        }

        return [.. keepersByName.Values];
    }


    private static void HandleUnloadedLink(Document doc, RevitLinkType linkType, ILogger? logger)
    {
        if (RevitLinkType.IsLoaded(doc, linkType.Id))
        {
            LogKept(logger, linkType, "loaded");
            return;
        }

        _ = TryDeleteLink(doc, linkType, "not loaded", logger);
    }


    private static bool TryDeleteLink(Document doc, RevitLinkType linkType, string reason, ILogger? logger, LogLevel level = LogLevel.Information)
    {
        // Describe the link first: the element is gone after Delete.
        ElementId id = linkType.Id;
        string name = SafeLinkName(linkType);
        string path = SafeLinkPath(linkType);
        int deleted;

        try
        {
            deleted = doc.Delete(id).Count;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Link NOT removed: {LinkName} (Id={ElementId}) | {Reason} | {Path}", name, id, reason, path);
            return false;
        }

        if (deleted == 0)
        {
            logger?.LogWarning("Link NOT removed: {LinkName} (Id={ElementId}) | {Reason} | {Path} | Delete returned no elements", name, id, reason, path);
            return false;
        }

        logger?.Log(level, "Link removed: {LinkName} (Id={ElementId}) | {Reason} | {Path} | {Count} element(s) deleted", name, id, reason, path, deleted);
        return true;
    }
}
