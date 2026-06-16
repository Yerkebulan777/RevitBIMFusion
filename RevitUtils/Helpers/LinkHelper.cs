using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers
{
    internal static class LinkHelper
    {
        public static void CheckAndRemoveUnloadedLinks(Document doc, ILogger? logger = null)
        {
            FilteredElementCollector collector = new(doc);
            collector = collector.OfClass(typeof(RevitLinkType));
            using Transaction trans = new(doc, "CheckLinks");
            Dictionary<string, RevitLinkType> linkNames = [];
            if (TransactionStatus.Started == trans.Start())
            {
                if (0 < collector.GetElementCount())
                {
                    foreach (ElementId id in collector.ToElementIds())
                    {
                        Element element = doc.GetElement(id);

                        if (element is RevitLinkType linkType)
                        {
                            string linkTypeName = linkType.Name;

                            lock (doc)
                            {
                                if (!linkNames.ContainsKey(linkTypeName))
                                {
                                    linkNames.Add(linkTypeName, linkType);

                                    AttachmentType attachmentType = linkType.AttachmentType;

                                    bool isLoaded = RevitLinkType.IsLoaded(doc, linkType.Id);

                                    if (!isLoaded && attachmentType == AttachmentType.Overlay)
                                    {
                                        // Если тип наложение удалить
                                        TryDeleteLink(doc, id, linkTypeName, logger);
                                    }
                                    else if (!isLoaded && attachmentType == AttachmentType.Attachment)
                                    {
                                        // Если тип прикрепление загрузить
                                        TryReloadLink(linkType, linkTypeName, logger);
                                    }
                                }
                                else
                                {
                                    TryDeleteLink(doc, id, linkTypeName, logger);
                                }
                            }
                        }
                    }

                    TransactionStatus status = trans.Commit();
                    logger?.LogDebug("Link check completed with status {Status}", status);
                }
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
                    ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(filePath) ?? throw new InvalidOperationException($"Invalid model path for {filePath}");
                    LinkLoadResult result = RevitLinkType.Create(doc, modelPath, options);

                    if (result.LoadResult == LinkLoadResultType.LinkLoaded)
                    {
                        RevitLinkInstance linkInstance = RevitLinkInstance.Create(doc, result.ElementId);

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
            LocationPoint? locationPoint = linkInstance.Location as LocationPoint;
            return locationPoint?.Point ?? XYZ.Zero;
        }


        private static void SetProjectCoordinates(Document doc, XYZ coordinates)
        {
            // Логика установки координат в проекте
            ProjectLocation projectLocation = doc.ActiveProjectLocation;
            LocationPoint? projectLocationPoint = projectLocation.Location as LocationPoint;
            _ = projectLocationPoint?.Point = coordinates;
        }

    }
}
