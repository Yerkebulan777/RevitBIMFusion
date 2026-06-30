using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class LinkHelper
{
    public static void CheckAndRemoveUnloadedLinks(Document doc, ILogger? logger = null)
    {
        FilteredElementCollector collector = new(doc);
        collector = collector.OfClass(typeof(RevitLinkType));

        if (collector.GetElementCount() != 0)
        {
            using Transaction trans = new(doc, "CheckLinks");

            trans.Start();

            Dictionary<string, RevitLinkType> linkNames = [];

            foreach (ElementId id in collector.ToElementIds())
            {
                Element element = doc.GetElement(id);
                if (element is RevitLinkType linkType)
                {
                    ProcessRevitLink(doc, id, linkType, linkNames, logger);
                }
            }

            TransactionStatus status = trans.Commit();
            logger?.LogDebug("Link check completed with status {Status}", status);
        }
    }


    private static void ProcessRevitLink(Document doc, ElementId id, RevitLinkType linkType, Dictionary<string, RevitLinkType> linkNames, ILogger? logger)
    {
        string linkTypeName = linkType.Name;

        if (linkNames.ContainsKey(linkTypeName))
        {
            TryDeleteLink(doc, id, linkTypeName, logger);
            return;
        }

        linkNames.Add(linkTypeName, linkType);

        if (RevitLinkType.IsLoaded(doc, linkType.Id))
        {
            return;
        }

        AttachmentType attachmentType = linkType.AttachmentType;

        if (attachmentType == AttachmentType.Overlay)
        {
            // Если тип наложение удалить
            TryDeleteLink(doc, id, linkTypeName, logger);
        }
        else if (attachmentType == AttachmentType.Attachment)
        {
            // Если тип прикрепление загрузить
            TryReloadLink(linkType, linkTypeName, logger);
        }
    }


    private static void TryReloadLink(RevitLinkType linkType, string linkTypeName, ILogger? logger = null)
    {
        try
        {
            _ = linkType.Reload();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to reload link '{LinkName}'", linkTypeName);
        }
    }


    private static void TryDeleteLink(Document doc, ElementId id, string linkTypeName, ILogger? logger = null)
    {
        try
        {
            _ = doc.Delete(id);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Failed to delete link '{LinkName}' (id={LinkId})", linkTypeName, id);
        }
    }


    public static void InsertRevitLinks(Document doc, List<string> filePaths)
    {
        RevitLinkOptions options = new(false);

        using Transaction transaction = new(doc);

        if (transaction.Start("InsertRevitLinks") == TransactionStatus.Started)
        {
            foreach (string filePath in filePaths)
            {
                ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(filePath);
                LinkLoadResult result = RevitLinkType.Create(doc, modelPath, options);

                if (result.LoadResult == LinkLoadResultType.LinkLoaded)
                {
                    var linkInstance = RevitLinkInstance.Create(doc, result.ElementId);

                    if (!IsSharedCoordinates(linkInstance))
                    {
                        XYZ linkCoordinates = GetLinkCoordinates(linkInstance);
                        SetProjectCoordinates(doc, linkCoordinates);
                    }
                }
            }
        }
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
