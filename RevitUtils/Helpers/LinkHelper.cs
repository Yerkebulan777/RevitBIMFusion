using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    public static void CheckAndRemoveUnloadedLinks(Document doc, ILogger? logger = null)
    {
        IList<Element> links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).ToElements();

        if (links.Count == 0)
        {
            return;
        }

        using Transaction trans = new(doc, "CheckLinks");

        _ = trans.Start();

        int deleted = 0;
        int reloaded = 0;
        HashSet<string> seen = [];
        foreach (Element element in links)
        {
            if (element is not RevitLinkType linkType)
            {
                continue;
            }

            (bool wasDeleted, bool wasReloaded) = ProcessRevitLink(doc, linkType.Id, linkType, seen, logger);
            if (wasDeleted)
            {
                deleted++;
            }

            if (wasReloaded)
            {
                reloaded++;
            }
        }

        _ = trans.Commit();

        if (deleted > 0 || reloaded > 0)
        {
            logger?.LogInformation("Link check: {Deleted} deleted, {Reloaded} reloaded", deleted, reloaded);
        }
    }


    private static (bool Deleted, bool Reloaded) ProcessRevitLink(
        Document doc, ElementId id, RevitLinkType linkType, HashSet<string> seen, ILogger? logger)
    {
        string name = linkType.Name;

        if (!seen.Add(name))
        {
            return (TryDeleteLink(doc, id, name, logger), false);
        }

        if (RevitLinkType.IsLoaded(doc, id))
        {
            return (false, false);
        }

        return linkType.AttachmentType switch
        {
            AttachmentType.Overlay => (TryDeleteLink(doc, id, name, logger), false),
            AttachmentType.Attachment => (false, TryReloadLink(linkType, name, logger)),
            _ => (false, false),
        };
    }


    private static bool TryReloadLink(RevitLinkType linkType, string linkTypeName, ILogger? logger = null)
    {
        try
        {
            LinkLoadResult result = linkType.Reload();
            if (result.LoadResult != LinkLoadResultType.LinkLoaded)
            {
                logger?.LogWarning("Reload failed for '{LinkName}': {LoadResult}", linkTypeName, result.LoadResult);
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to reload '{LinkName}'", linkTypeName);
            return false;
        }
    }


    private static bool TryDeleteLink(Document doc, ElementId id, string linkTypeName, ILogger? logger = null)
    {
        try
        {
            _ = doc.Delete(id);
            return true;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to delete '{LinkName}'", linkTypeName);
            return false;
        }
    }


    public static void InsertRevitLinks(Document doc, List<string> filePaths, ILogger? logger = null)
    {
        RevitLinkOptions options = new(false);

        using Transaction transaction = new(doc);
        if (transaction.Start("InsertRevitLinks") != TransactionStatus.Started)
        {
            logger?.LogError("InsertRevitLinks: failed to start transaction");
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
                logger?.LogWarning("Failed to load '{FilePath}': {LoadResult}", filePath, result.LoadResult);
                continue;
            }

            loaded++;
            var linkInstance = RevitLinkInstance.Create(doc, result.ElementId);

            if (IsSharedCoordinates(linkInstance))
            {
                continue;
            }

            SetProjectCoordinates(doc, GetLinkCoordinates(linkInstance));
        }

        _ = transaction.Commit();
        logger?.LogInformation("InsertRevitLinks: {Loaded} loaded, {Failed} failed", loaded, failed);
    }


    private static bool IsSharedCoordinates(RevitLinkInstance linkInstance)
    {
        ProjectLocation location = linkInstance.Document.ActiveProjectLocation;
        Transform linkTransform = linkInstance.GetTransform();
        Transform projectTransform = location.GetTransform();
        return linkTransform.AlmostEqual(projectTransform);
    }

    private static XYZ GetLinkCoordinates(RevitLinkInstance linkInstance)
    {
        if (linkInstance.Location is LocationPoint point)
        {
            // Return the coordinates of the link instance
            return point.Point;
        }

        return XYZ.Zero;
    }

    private static void SetProjectCoordinates(Document doc, XYZ coordinates)
    {
        if (doc.ActiveProjectLocation.Location is LocationPoint point)
        {
            point.Point = coordinates;
        }
    }
}
