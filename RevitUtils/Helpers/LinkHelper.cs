using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    public static void CheckAndRemoveUnloadedLinks(Document doc, ILogger? logger = null)
    {
        FilteredElementCollector collector = new(doc);
        collector = collector.OfClass(typeof(RevitLinkType));

        int totalCount = collector.GetElementCount();
        logger?.LogDebug("Link check started: {Total} RevitLinkType element(s) found in document", totalCount);

        if (totalCount == 0)
        {
            logger?.LogDebug("Link check skipped: no links in document");
            return;
        }

        using Transaction trans = new(doc, "CheckLinks");

        _ = trans.Start();

        Dictionary<string, RevitLinkType> linkNames = [];
        LinkCheckStats stats = new();

        foreach (ElementId id in collector.ToElementIds())
        {
            Element element = doc.GetElement(id);
            if (element is RevitLinkType linkType)
            {
                ProcessRevitLink(doc, id, linkType, linkNames, stats, logger);
            }
            else
            {
                logger?.LogWarning("Element {ElementId} matched RevitLinkType filter but is not a RevitLinkType (actual type: {ActualType})", id, element?.GetType().Name ?? "null");
            }
        }

        TransactionStatus status = trans.Commit();
        logger?.LogInformation(
            "Link check completed with status {Status}: {Total} link(s) inspected, {Duplicates} duplicate(s) removed, {Deleted} overlay(s) deleted, {Reloaded} attachment(s) reloaded, {ReloadFailed} reload failure(s), {DeleteFailed} delete failure(s)",
            status, totalCount, stats.DuplicatesRemoved, stats.OverlaysDeleted, stats.AttachmentsReloaded, stats.ReloadFailures, stats.DeleteFailures);
    }


    private static void ProcessRevitLink(Document doc, ElementId id, RevitLinkType linkType, Dictionary<string, RevitLinkType> linkNames, LinkCheckStats stats, ILogger? logger)
    {
        string linkTypeName = linkType.Name;

        if (linkNames.ContainsKey(linkTypeName))
        {
            logger?.LogDebug("Link '{LinkName}' (id={LinkId}) is a duplicate of an already processed link, removing", linkTypeName, id);
            if (TryDeleteLink(doc, id, linkTypeName, logger))
            {
                stats.DuplicatesRemoved++;
            }
            else
            {
                stats.DeleteFailures++;
            }
            return;
        }

        linkNames.Add(linkTypeName, linkType);

        if (RevitLinkType.IsLoaded(doc, linkType.Id))
        {
            logger?.LogDebug("Link '{LinkName}' (id={LinkId}) is loaded, no action needed", linkTypeName, id);
            return;
        }

        AttachmentType attachmentType = linkType.AttachmentType;
        logger?.LogDebug("Link '{LinkName}' (id={LinkId}) is unloaded, attachment type={AttachmentType}", linkTypeName, id, attachmentType);

        if (attachmentType == AttachmentType.Overlay)
        {
            // Если тип наложение удалить
            logger?.LogInformation("Deleting unloaded overlay link '{LinkName}' (id={LinkId})", linkTypeName, id);
            if (TryDeleteLink(doc, id, linkTypeName, logger))
            {
                stats.OverlaysDeleted++;
            }
            else
            {
                stats.DeleteFailures++;
            }
        }
        else if (attachmentType == AttachmentType.Attachment)
        {
            // Если тип прикрепление загрузить
            logger?.LogInformation("Reloading unloaded attachment link '{LinkName}' (id={LinkId})", linkTypeName, id);
            if (TryReloadLink(linkType, linkTypeName, logger))
            {
                stats.AttachmentsReloaded++;
            }
            else
            {
                stats.ReloadFailures++;
            }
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


    private sealed class LinkCheckStats
    {
        public int DuplicatesRemoved { get; set; }
        public int OverlaysDeleted { get; set; }
        public int AttachmentsReloaded { get; set; }
        public int ReloadFailures { get; set; }
        public int DeleteFailures { get; set; }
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

            if (result.LoadResult == LinkLoadResultType.LinkLoaded)
            {
                loaded++;
                logger?.LogDebug("Link loaded from '{FilePath}' (elementId={ElementId})", filePath, result.ElementId);

                var linkInstance = RevitLinkInstance.Create(doc, result.ElementId);

                if (!IsSharedCoordinates(linkInstance))
                {
                    XYZ linkCoordinates = GetLinkCoordinates(linkInstance);
                    logger?.LogDebug("Link '{FilePath}' does not share coordinates with host, aligning to {Coordinates}", filePath, linkCoordinates);
                    SetProjectCoordinates(doc, linkCoordinates);
                }
                else
                {
                    logger?.LogDebug("Link '{FilePath}' already shares coordinates with host", filePath);
                }
            }
            else
            {
                failed++;
                logger?.LogWarning("Failed to load link from '{FilePath}': {LoadResult}", filePath, result.LoadResult);
            }
        }

        TransactionStatus status = transaction.Commit();
        logger?.LogInformation("InsertRevitLinks completed with status {Status}: {Loaded} loaded, {Failed} failed out of {Total}", status, loaded, failed, filePaths.Count);
    }


    private static bool IsSharedCoordinates(RevitLinkInstance linkInstance)
    {
        // Получаем координаты связанной модели
        Transform linkTransform = linkInstance.GetTransform();

        Document hostDoc = linkInstance.Document;
        ProjectLocation projectLocation = hostDoc.ActiveProjectLocation;
        Transform hostTransform = projectLocation.GetTransform();

        // Сравниваем трансформации
        return linkTransform.AlmostEqual(hostTransform);
    }


    private static XYZ GetLinkCoordinates(RevitLinkInstance linkInstance)
    {
        // Логика получения координат из связи
        var locationPoint = linkInstance.Location as LocationPoint;
        return locationPoint?.Point ?? XYZ.Zero;
    }


    private static void SetProjectCoordinates(Document doc, XYZ coordinates)
    {
        // Логика установки координат в проекте
        ProjectLocation projectLocation = doc.ActiveProjectLocation;
        var projectLocationPoint = projectLocation.Location as LocationPoint;
        _ = projectLocationPoint?.Point = coordinates;
    }

}
