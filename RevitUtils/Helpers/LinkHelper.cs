using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    public static void CheckAndRemoveUnloadedLinks(Document doc, ILogger? logger = null)
    {
        IList<Element> links = new FilteredElementCollector(doc)
            .OfClass(typeof(RevitLinkType))
            .ToElements();

        if (links.Count == 0)
        {
            logger?.LogDebug("Link check skipped: no links in document");
            return;
        }

        logger?.LogDebug("Link check started: {Total} RevitLinkType element(s) found in document", links.Count);

        using Transaction trans = new(doc, "CheckLinks");
        _ = trans.Start();

        HashSet<string> seen = [];
        foreach (Element element in links)
        {
            if (element is RevitLinkType linkType)
            {
                ProcessRevitLink(doc, linkType.Id, linkType, seen, logger);
            }
            else
            {
                logger?.LogWarning(
                    "Element {ElementId} matched RevitLinkType filter but is not a RevitLinkType (actual type: {ActualType})",
                    element?.Id, element?.GetType().Name ?? "null");
            }
        }

        TransactionStatus status = trans.Commit();
        logger?.LogInformation("Link check completed with status {Status}: {Total} link(s) inspected", status, links.Count);
    }


    private static void ProcessRevitLink(Document doc, ElementId id, RevitLinkType linkType, HashSet<string> seen, ILogger? logger)
    {
        string name = linkType.Name;

        if (!seen.Add(name))
        {
            logger?.LogDebug("Link '{LinkName}' (id={LinkId}) is a duplicate, removing", name, id);
            _ = TryDeleteLink(doc, id, name, logger);
            return;
        }

        if (RevitLinkType.IsLoaded(doc, id))
        {
            return;
        }

        switch (linkType.AttachmentType)
        {
            case AttachmentType.Overlay:
                logger?.LogInformation("Deleting unloaded overlay link '{LinkName}' (id={LinkId})", name, id);
                _ = TryDeleteLink(doc, id, name, logger);
                break;

            case AttachmentType.Attachment:
                logger?.LogInformation("Reloading unloaded attachment link '{LinkName}' (id={LinkId})", name, id);
                _ = TryReloadLink(linkType, name, logger);
                break;
        }
    }


    private static bool TryReloadLink(RevitLinkType linkType, string linkTypeName, ILogger? logger = null)
    {
        try
        {
            LinkLoadResult result = linkType.Reload();
            logger?.LogDebug("Reload of link '{LinkName}' finished with result {LoadResult}", linkTypeName, result.LoadResult);
            return result.LoadResult == LinkLoadResultType.LinkLoaded;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to reload link '{LinkName}'", linkTypeName);
            return false;
        }
    }


    private static bool TryDeleteLink(Document doc, ElementId id, string linkTypeName, ILogger? logger = null)
    {
        try
        {
            ICollection<ElementId> deletedIds = doc.Delete(id);
            logger?.LogDebug("Deleted link '{LinkName}' (id={LinkId}), {DeletedCount} element(s) removed total", linkTypeName, id, deletedIds?.Count ?? 0);
            return true;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to delete link '{LinkName}' (id={LinkId})", linkTypeName, id);
            return false;
        }
    }


    public static void InsertRevitLinks(Document doc, List<string> filePaths, ILogger? logger = null)
    {
        RevitLinkOptions options = new(false);
        logger?.LogDebug("InsertRevitLinks started: {Count} file path(s) to insert", filePaths.Count);

        using Transaction transaction = new(doc);
        if (transaction.Start("InsertRevitLinks") != TransactionStatus.Started)
        {
            logger?.LogError("InsertRevitLinks aborted: failed to start transaction");
            return;
        }

        int loaded = 0;
        int failed = 0;

        foreach (string filePath in filePaths)
        {
            ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(filePath);
            LinkLoadResult result = RevitLinkType.Create(doc, modelPath, options);

            if (result.LoadResult != LinkLoadResultType.LinkLoaded)
            {
                failed++;
                logger?.LogWarning("Failed to load link from '{FilePath}': {LoadResult}", filePath, result.LoadResult);
                continue;
            }

            loaded++;
            logger?.LogDebug("Link loaded from '{FilePath}' (elementId={ElementId})", filePath, result.ElementId);

            RevitLinkInstance linkInstance = RevitLinkInstance.Create(doc, result.ElementId);
            if (IsSharedCoordinates(linkInstance))
            {
                logger?.LogDebug("Link '{FilePath}' already shares coordinates with host", filePath);
                continue;
            }

            XYZ linkCoordinates = GetLinkCoordinates(linkInstance);
            logger?.LogDebug("Link '{FilePath}' does not share coordinates with host, aligning to {Coordinates}", filePath, linkCoordinates);
            SetProjectCoordinates(doc, linkCoordinates);
        }

        TransactionStatus status = transaction.Commit();
        logger?.LogInformation(
            "InsertRevitLinks completed with status {Status}: {Loaded} loaded, {Failed} failed out of {Total}",
            status, loaded, failed, filePaths.Count);
    }


    private static bool IsSharedCoordinates(RevitLinkInstance linkInstance) =>
        linkInstance.GetTransform().AlmostEqual(linkInstance.Document.ActiveProjectLocation.GetTransform());


    private static XYZ GetLinkCoordinates(RevitLinkInstance linkInstance) =>
        (linkInstance.Location as LocationPoint)?.Point ?? XYZ.Zero;


    private static void SetProjectCoordinates(Document doc, XYZ coordinates)
    {
        if (doc.ActiveProjectLocation.Location is LocationPoint point)
        {
            point.Point = coordinates;
        }
    }
}
