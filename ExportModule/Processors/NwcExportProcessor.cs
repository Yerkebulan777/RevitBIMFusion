using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using RevitUtils.Models;
using System.Collections.Generic;
using System.IO;

namespace ExportModule.Processors
{
    public sealed class NwcExportProcessor(
        ILogger<NwcExportProcessor> logger,
        DirectoryService directoryService) : SheetProcessorBase(logger, directoryService)
    {
        public override ExportType Type => ExportType.Nwc;
        public override string FileExtension => ".nwc";
        public override string FolderName => "05_NWC";

        private static readonly BuiltInCategory[] CategoriesToHide =
        [
            BuiltInCategory.OST_MassForm,
            BuiltInCategory.OST_Lines
        ];

        /// <summary>
        /// NWC не использует sheets. Execute полностью переопределён.
        /// </summary>
        public override ExportResult Execute(UIDocument uidoc, ExportRequest request)
        {
            bool viewWasCreated = false;
            bool exportFailed = true;
            View3D? exportView = null;

            try
            {
                string exportDirectory = directoryService.EnsureCreated(
                    Path.Combine(request.BaseExportDirectory, FolderName));

                string outputFilePath = Path.Combine(exportDirectory, $"{request.RevitFileName}{FileExtension}");

                logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

                // Используем ViewHelper.Get3dView вместо inline GetOrCreate3DView
                (exportView, viewWasCreated) = GetOrCreate3DView(uidoc.Document, "3DNavisView");

                if (exportView == null)
                {
                    return ExportResult.Failure("Cannot create 3D view for NWC export.");
                }

                Configure3DView(uidoc.Document, exportView);

                NavisworksExportOptions nwcOptions = CreateNavisworksOptions(exportView.Id);

                string exportDir = Path.GetDirectoryName(outputFilePath)!;
                string fileName = Path.GetFileNameWithoutExtension(outputFilePath);

                uidoc.Document.Export(exportDir, fileName, nwcOptions);

                if (File.Exists(outputFilePath))
                {
                    long fileSize = new FileInfo(outputFilePath).Length;
                    logger.LogInformation("NWC export completed: {Size} bytes", fileSize);
                    exportFailed = false;
                    return ExportResult.Success(outputFilePath, TimeSpan.Zero,
                        sheetsCount: 1, outputSizeBytes: fileSize);
                }

                logger.LogError("NWC file was not created at {Path}", CommonUtils.FileSystem.PathHelper.SanitizeForLog(outputFilePath));
                return ExportResult.Failure($"NWC file was not created at {outputFilePath}.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "NWC export failed");
                return ExportResult.Failure($"NWC export exception: {ex.Message}");
            }
            finally
            {
                // M0.4: Если создали временный 3D-вид, а экспорт упал — удаляем.
                // На успехе вид остаётся для переиспользования в следующих экспортах.
                if (viewWasCreated && exportFailed && exportView != null && exportView.IsValidObject)
                {
                    CleanupTemporaryView(uidoc.Document, exportView);
                }
            }
        }

        public override bool CanExport(UIDocument uidoc)
        {
            if (uidoc?.Document == null)
            {
                logger.LogWarning("NWC export skipped: active document is not available");
                return false;
            }

            IEnumerable<Element> collector = uidoc.Document.CollectElements()
                .WhereElementIsNotElementType()
                .Where(e => e.Category != null);

            if (!collector.Any())
            {
                logger.LogWarning("NWC export skipped: document contains no exportable elements with categories");
                return false;
            }

            return true;
        }

        protected override string GetExportDirectory(ExportRequest request) =>
            Path.Combine(request.BaseExportDirectory, FolderName);

        /// <summary>
        /// NWC не использует sheets. ExportCore не вызывается — Execute переопределён.
        /// </summary>
        protected override ExportResult ExportCore(Document doc, List<SheetModel> sheets, string exportDir, ExportRequest request)
            => throw new InvalidOperationException("NwcExportProcessor uses overridden Execute, not ExportCore");

        /// <summary>
        /// Находит или создаёт 3D-вид для NWC экспорта через ViewHelper.
        /// Возвращает кортеж (view, wasCreated) для отслеживания созданных видов.
        /// </summary>
        private (View3D? view, bool wasCreated) GetOrCreate3DView(Document doc, string viewName)
        {
            // Проверяем, существует ли уже вид с таким именем
            bool exists = doc.CollectElements()
                .OfClass<View3D>()
                .Cast<View3D>()
                .Any(v => !v.IsTemplate && v.Name.Equals(viewName, StringComparison.OrdinalIgnoreCase));

            if (exists)
            {
                logger.LogDebug("Using existing 3D view '{ViewName}'", viewName);
                View3D existing = ViewHelper.Get3dView(doc, viewName);
                return (existing, false);
            }

            try
            {
                View3D created = ViewHelper.Create3DView(doc, viewName, logger);
                logger.LogDebug("Created new 3D view '{ViewName}'", viewName);
                return (created, true);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to create 3D view '{ViewName}', falling back to first available", viewName);
                View3D? fallback = doc.CollectElements()
                    .OfClass<View3D>()
                    .Cast<View3D>()
                    .FirstOrDefault(v => !v.IsTemplate);

                return (fallback, false);
            }
        }

        private void Configure3DView(Document doc, View3D view)
        {
            using Transaction transaction = new(doc, "Configure 3D view for NWC export");
            transaction.Start();

            try
            {
                view.DetailLevel = ViewDetailLevel.Fine;
                view.DisplayStyle = DisplayStyle.ShadingWithEdges;

                foreach (BuiltInCategory category in CategoriesToHide)
                {
                    ElementId categoryId = new(category);
                    if (view.CanCategoryBeHidden(categoryId))
                    {
                        view.SetCategoryHidden(categoryId, true);
                    }
                }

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
                System.Collections.Generic.List<ElementId> elementsToHide = new FilteredElementCollector(doc, view.Id)
                    .WhereElementIsNotElementType()
                    .Where(e => e.Name is not null && e.Name.StartsWith(prefix, System.StringComparison.Ordinal))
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

        private void CleanupTemporaryView(Document doc, View3D view)
        {
            try
            {
                using Transaction tx = new(doc, "Clean up NWC export view");
                tx.Start();
                doc.Delete(view.Id);
                tx.Commit();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to clean up temporary 3D view");
            }
        }
    }
}
