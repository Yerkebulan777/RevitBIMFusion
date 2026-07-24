using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    public static void CheckAndRemoveUnloadedLinks(Document doc, string sectionName, ILogger? logger = null)
    {
        IList<Element> links = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).ToElements();

        if (links.Count > 0)
        {
            using Transaction trans = new(doc, "CheckLinks");

            _ = trans.Start();

            int loaded = 0;
            int deleted = 0;

            HashSet<string> seen = [];

            foreach (Element element in links)
            {
                if (element is RevitLinkType linkType)
                {
                    bool Loaded = ProcessRevitLink(doc, linkType.Id, linkType, sectionName, seen, logger);

                    if (!Loaded)
                    {
                        deleted++;
                    }

                    if (Loaded)
                    {
                        loaded++;
                    }
                }
            }

            _ = trans.Commit();

            if (deleted > 0 || loaded > 0)
            {
                logger?.LogInformation("Link check: {Deleted} deleted, {Reloaded} loaded", deleted, loaded);
            }
        }
    }


    private static bool ProcessRevitLink(Document doc, ElementId id, RevitLinkType linkType, string currentSection, HashSet<string> seen, ILogger? logger)
    {
        string name = linkType.Name;

        if (!seen.Add(name))
        {
            return !TryDeleteLink(doc, id, name, logger);
        }

        if (!RevitLinkType.IsLoaded(doc, id))
        {
            return linkType.AttachmentType switch
            {
                AttachmentType.Overlay => !TryDeleteLink(doc, id, name, logger),
                AttachmentType.Attachment => TryReloadLink(linkType, name, logger),
                _ => throw new InvalidOperationException("Unexpected AttachmentType: " + linkType.AttachmentType)
            };
        }

        string? sectionKey = DirectoryLocator.FindSectionKey(name);

        if (sectionKey == null || (currentSection == "KG" && !sectionKey.EndsWith("M")))
        {
            logger?.LogDebug("Link in section '{SectionKey}' will be deleted", sectionKey);
            return !TryDeleteLink(doc, id, name, logger);
        }

        return true;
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
            return doc.Delete(id).Any();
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
