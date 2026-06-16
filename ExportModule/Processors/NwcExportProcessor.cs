using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace ExportModule.Processors
{
    public class NwcExportProcessor(ILogger<NwcExportProcessor> logger) : IExportProcessor
    {
        public ExportType Type => ExportType.Nwc;
        public string FileExtension => ".nwc";
        public string FolderName => "05_NWC";

        private static readonly BuiltInCategory[] CategoriesToHide = new[]
        {
            BuiltInCategory.OST_MassForm,
            BuiltInCategory.OST_Lines
        };

        public ExportResult Execute(UIDocument uidoc, ExportRequest request)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool viewWasCreated = false;
            bool exportFailed = true;
            View3D? exportView = null;
            StringBuilder errors = new();

            try
            {
                string exportDirectory = Path.Combine(request.BaseExportDirectory, FolderName);
                _ = Directory.CreateDirectory(exportDirectory);

                string outputFilePath = Path.Combine(exportDirectory, $"{request.RevitFileName}{FileExtension}");

                logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

                // Получаем или создаем 3D вид для экспорта
                (exportView, viewWasCreated) = GetOrCreate3DView(uidoc.Document, "3DNavisView");

                if (exportView == null)
                {
                    _ = errors.AppendLine("Cannot create 3D view for NWC export.");
                    return ExportResult.Failure(errors.ToString());
                }

                // Настраиваем 3D вид
                Configure3DView(uidoc.Document, exportView);

                // Создаем опции экспорта
                NavisworksExportOptions nwcOptions = CreateNavisworksOptions(exportView.Id);

                // Выполняем экспорт
                string exportDir = Path.GetDirectoryName(outputFilePath)!;
                string fileName = Path.GetFileNameWithoutExtension(outputFilePath);

                uidoc.Document.Export(exportDir, fileName, nwcOptions);

                stopwatch.Stop();

                if (File.Exists(outputFilePath))
                {
                    if (request.OpenFolderAfterExport)
                    {
                        OpenFolder(exportDirectory);
                    }

                    logger.LogInformation("NWC export completed in {Elapsed:F2}s", stopwatch.Elapsed.TotalSeconds);
                    exportFailed = false;
                    return ExportResult.Success(outputFilePath, stopwatch.Elapsed);
                }
                else
                {
                    logger.LogError("NWC file was not created at {Path}", outputFilePath);
                    _ = errors.AppendLine($"NWC file was not created at {outputFilePath}.");
                    return ExportResult.Failure(errors.ToString());
                }
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                logger.LogError(ex, "NWC export failed");
                _ = errors.AppendLine($"NWC export exception: {ex.Message}");
                return ExportResult.Failure(errors.ToString());
            }
            finally
            {
                // M0.4: Если создали мусорный 3D-вид, а экспорт упал — удаляем
                if (viewWasCreated && exportFailed && exportView != null && exportView.IsValidObject)
                {
                    try
                    {
                        using Transaction tx = new(uidoc.Document, "Clean up NWC export view");
                        tx.Start();
                        uidoc.Document.Delete(exportView.Id);
                        tx.Commit();
                        logger.LogDebug("Cleaned up temporary 3D view '3DNavisView'");
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Failed to clean up temporary 3D view");
                    }
                }
            }
        }

        public bool CanExport(UIDocument uidoc)
        {
            if (uidoc?.Document == null)
            {
                logger.LogWarning("NWC export skipped: active document is not available");
                return false;
            }

            // M0.1: Убираем get_Geometry — достаточно проверки категории
            IEnumerable<Element> collector = new FilteredElementCollector(uidoc.Document)
                .WhereElementIsNotElementType()
                .Where(e => e.Category != null);

            if (!collector.Any())
            {
                logger.LogWarning("NWC export skipped: document contains no exportable elements with categories");
                return false;
            }

            return true;
        }

        private (View3D? view, bool wasCreated) GetOrCreate3DView(Document doc, string viewName)
        {
            // Ищем существующий 3D вид
            View3D? existing3DView = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => v.Name.Equals(viewName, StringComparison.OrdinalIgnoreCase));

            if (existing3DView != null)
            {
                logger.LogDebug("Using existing 3D view '{ViewName}'", viewName);
                return (existing3DView, false);
            }

            // Создаем новый 3D вид
            try
            {
                using Transaction transaction = new(doc, "Create 3D view for NWC export");
                transaction.Start();

                ViewFamilyType? viewFamilyType = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewFamilyType))
                    .Cast<ViewFamilyType>()
                    .FirstOrDefault(vft => vft.ViewFamily == ViewFamily.ThreeDimensional);

                if (viewFamilyType != null)
                {
                    View3D view3D = View3D.CreateIsometric(doc, viewFamilyType.Id);
                    view3D.Name = viewName;
                    transaction.Commit();
                    logger.LogDebug("Created new 3D view '{ViewName}'", viewName);
                    return (view3D, true);
                }

                transaction.RollBack();
                logger.LogWarning("No 3D view family type found");
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to create 3D view '{ViewName}', falling back to first available", viewName);
                // Возвращаем любой доступный 3D вид
                View3D? fallbackView = new FilteredElementCollector(doc)
                    .OfClass(typeof(View3D))
                    .Cast<View3D>()
                    .FirstOrDefault(v => !v.IsTemplate);

                return (fallbackView, false);
            }

            return (null, false);
        }

        private void Configure3DView(Document doc, View3D view)
        {
            using Transaction transaction = new(doc, "Configure 3D view for NWC export");
            transaction.Start();

            try
            {
                // Настройки отображения
                view.DetailLevel = ViewDetailLevel.Fine;
                view.DisplayStyle = DisplayStyle.ShadingWithEdges;

                // Скрываем ненужные категории
                foreach (BuiltInCategory category in CategoriesToHide)
                {
                    ElementId categoryId = new(category);
                    if (view.CanCategoryBeHidden(categoryId))
                    {
                        view.SetCategoryHidden(categoryId, true);
                    }
                }

                // Скрываем элементы начинающиеся с #
                HideElementsWithNamePrefix(doc, view, "#");

                transaction.Commit();
                logger.LogDebug("Configured 3D view '{ViewName}'", view.Name);
            }
            catch (Exception ex)
            {
                transaction.RollBack();
                logger.LogWarning(ex, "Failed to configure 3D view '{ViewName}'", view.Name);
            }
        }

        private void HideElementsWithNamePrefix(Document doc, View view, string prefix)
        {
            try
            {
                List<ElementId> elementsToHide = new FilteredElementCollector(doc, view.Id)
                    .WhereElementIsNotElementType()
                    .Where(e => e.Name is not null && e.Name.StartsWith(prefix, StringComparison.Ordinal))
                    .Select(e => e.Id)
                    .ToList();

                if (elementsToHide.Count > 0)
                {
                    view.HideElements(elementsToHide);
                    logger.LogDebug("Hidden {Count} elements with name prefix '{Prefix}'", elementsToHide.Count, prefix);
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to hide elements by name prefix '{Prefix}'", prefix);
            }
        }

        private static NavisworksExportOptions CreateNavisworksOptions(ElementId viewId)
        {
            return new NavisworksExportOptions
            {
                ExportScope = NavisworksExportScope.View,
                Coordinates = NavisworksCoordinates.Shared,
                ConvertElementProperties = true,
                ExportRoomAsAttribute = true,
                DivideFileIntoLevels = true,
                ExportRoomGeometry = false,
                ExportParts = false,
                ExportLinks = false,
                ExportUrls = false,
                ViewId = viewId
            };
        }

        private static void OpenFolder(string folderPath)
        {
            ExplorerWindowService.OpenFolder(folderPath);
        }
    }
}
