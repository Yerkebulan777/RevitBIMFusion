using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    /// <summary>
    /// Готовит связи документа к экспорту.
    /// Возвращает предупреждения для пользователя (невалидные связи удалены и т.п.).
    /// </summary>
    public static IReadOnlyList<string> ManageDocumentLinks(Document doc, string activeSection, ILogger? logger = null)
    {
        var warnings = new List<string>();

        using Transaction trans = new(doc, "CheckLinks");

        _ = trans.Start();

        IReadOnlyList<ElementId> uniqueLinkIds = DeduplicateLinksByName(doc, logger);

        foreach (ElementId linkId in uniqueLinkIds)
        {
            if (doc.GetElement(linkId) is not RevitLinkType linkType || !linkType.IsValidObject)
            {
                continue;
            }

            if (activeSection == "STR")
            {
                HandleStrSectionLink(doc, linkType, warnings, logger);
            }
            else if (HandleUnloadedLink(doc, linkType, logger))
            {
                continue;
            }
        }

        _ = trans.Commit();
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
            return;
        }

        ModelPath modelPath = externalFileReference.GetAbsolutePath();
        string linkPath = ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
        string path = DirectoryLocator.GetBaseDirectory(linkPath, out string sectionName);
        logger?.LogDebug("Get link section by path: {Path} -> {SectionName} ", path, sectionName);

        // Для секции КЖ удаляем все связи кроме раздела электрики (если она загружена)
        if (!RevitLinkType.IsLoaded(doc, linkType.Id) || !sectionName.Equals("ELE"))
        {
            _ = TryDeleteLink(doc, linkType.Id, SafeLinkName(linkType), logger);
        }
    }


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
        return message.IndexOf("referenced object is not valid", StringComparison.OrdinalIgnoreCase) >= 0
            || message.IndexOf("is not a valid object", StringComparison.OrdinalIgnoreCase) >= 0;
    }


    private static void RemoveInvalidLink(Document doc, RevitLinkType linkType, List<string> warnings, ILogger? logger)
    {
        string name = SafeLinkName(linkType);
        ElementId id = linkType.Id;

        if (linkType.IsValidObject && TryDeleteLink(doc, id, name, logger))
        {
            warnings.Add($"Удалена недействительная связь '{name}'");
            logger?.LogWarning("Removed invalid Revit link '{LinkName}' (ElementId={ElementId})", name, id);
            return;
        }

        warnings.Add($"Недействительная связь '{name}' — удалить не удалось");
        logger?.LogWarning("Invalid Revit link '{LinkName}' (ElementId={ElementId}) could not be deleted", name, id);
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
        // Revit запрещает Delete/Modify, пока жив FilteredElementIterator.
        // Сначала полный снимок Id (итератор закрывается), потом удаляем дубликаты.
        List<ElementId> allIds = [.. new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).ToElementIds()];

        Dictionary<string, ElementId> keepersByName = new(10);

        foreach (ElementId linkId in allIds)
        {
            if (doc.GetElement(linkId) is not RevitLinkType link || !link.IsValidObject)
            {
                continue;
            }

            string name = link.Name;

            if (keepersByName.TryGetValue(name, out ElementId keeperId))
            {
                bool isLinkLoaded = RevitLinkType.IsLoaded(doc, linkId);
                bool isKeeperLoaded = RevitLinkType.IsLoaded(doc, keeperId);

                if (isLinkLoaded && !isKeeperLoaded)
                {
                    if (TryDeleteLink(doc, keeperId, name, logger))
                    {
                        keepersByName[name] = linkId;
                    }
                }
                else if (TryDeleteLink(doc, linkId, name, logger))
                {
                    continue;
                }

                continue;
            }

            keepersByName[name] = linkId;
        }

        return [.. keepersByName.Values];
    }


    private static bool HandleUnloadedLink(Document doc, RevitLinkType linkType, ILogger? logger)
    {
        return !RevitLinkType.IsLoaded(doc, linkType.Id) && linkType.AttachmentType switch
        {
            AttachmentType.Attachment => TryReloadLink(linkType, SafeLinkName(linkType), logger),
            AttachmentType.Overlay => !TryDeleteLink(doc, linkType.Id, SafeLinkName(linkType), logger),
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
