using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    public static void CheckAndRemoveUnloadedLinks(Document doc, string activeSection, ILogger? logger = null)
    {
        using Transaction trans = new(doc, "CheckLinks");

        _ = trans.Start();

        List<RevitLinkType> uniqueLinks = DeduplicateLinksByName(doc, logger);

        foreach (RevitLinkType linkType in uniqueLinks)
        {
            if (activeSection == "STR")
            {
                ExternalFileReference externalFileReference = linkType.GetExternalFileReference();

                if (externalFileReference != null)
                {
                    ModelPath modelPath = externalFileReference.GetAbsolutePath();
                    string linkPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
                    string path = DirectoryLocator.GetBaseDirectory(linkPath, out string sectionName);
                    logger?.LogDebug("Get link section by path: {Path} -> {SectionName} ", path, sectionName);

                    // Для секции КЖ удаляем все связи кроме раздела электрики (если она загружена)

                    if (!RevitLinkType.IsLoaded(doc, linkType.Id) || !sectionName.Equals("ELE"))
                    {
                        if (TryDeleteLink(doc, linkType.Id, linkType.Name, logger))
                        {
                            // Successfully deleted the link
                        }
                    }
                }
            }
            else if (HandleUnloadedLink(doc, linkType, logger))
            {
                // Successfully handled the unloaded link
            }
        }

        _ = trans.Commit();
    }


    private static List<RevitLinkType> DeduplicateLinksByName(Document doc, ILogger? logger)
    {
        Dictionary<string, RevitLinkType> keepersByName = new(10);

        foreach (RevitLinkType link in new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).Cast<RevitLinkType>())
        {
            if (keepersByName.TryGetValue(link.Name, out RevitLinkType keeper))
            {
                bool linkLoaded = RevitLinkType.IsLoaded(doc, link.Id);

                if (linkLoaded && !RevitLinkType.IsLoaded(doc, keeper.Id))
                {
                    if (TryDeleteLink(doc, keeper.Id, keeper.Name, logger))
                    {
                        keepersByName[link.Name] = link;
                    }
                }
                else if (TryDeleteLink(doc, link.Id, link.Name, logger))
                {
                    // Successfully deleted the duplicate link
                }
            }
            else
            {
                keepersByName[link.Name] = link;
            }
        }

        return [.. keepersByName.Values];
    }


    private static bool HandleUnloadedLink(Document doc, RevitLinkType linkType, ILogger? logger)
    {
        return !RevitLinkType.IsLoaded(doc, linkType.Id) && linkType.AttachmentType switch
        {
            AttachmentType.Attachment => TryReloadLink(linkType, linkType.Name, logger),
            AttachmentType.Overlay => !TryDeleteLink(doc, linkType.Id, linkType.Name, logger),
            _ => throw new InvalidOperationException("Unexpected AttachmentType: " + linkType.AttachmentType)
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
            return doc.Delete(id).Count != 0;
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

        if (transaction.Start("InsertRevitLinks") == TransactionStatus.Started)
        {
            int loaded = 0;

            foreach (string filePath in filePaths)
            {
                ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(filePath);
                LinkLoadResult result = RevitLinkType.Create(doc, modelPath, options);

                if (result.LoadResult == LinkLoadResultType.LinkLoaded)
                {
                    loaded++;

                    var linkInstance = RevitLinkInstance.Create(doc, result.ElementId);

                    if (IsSharedCoordinates(linkInstance))
                    {
                        continue;
                    }

                    SetProjectCoordinates(doc, GetLinkCoordinates(linkInstance));
                }
            }

            _ = transaction.Commit();

            logger?.LogInformation("InsertRevitLinks: {Loaded} loaded ", loaded);
        }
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
