using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using System.IO;
using System.Text;

namespace ExportModule.Processors
{
    public class NwcExportProcessor(ILogger<NwcExportProcessor> logger, DirectoryService directoryService) : IExportProcessor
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
            bool viewWasCreated = false;
            bool exportFailed = true;
            View3D? exportView = null;
            StringBuilder errors = new();

            try
            {
                string exportDirectory = directoryService.EnsureCreated(
                    Path.Combine(request.BaseExportDirectory, FolderName));

                string outputFilePath = Path.Combine(exportDirectory, $"{request.RevitFileName}{FileExtension}");

                logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

                (exportView, viewWasCreated) = GetOrCreate3DView(uidoc.Document, "3DNavisView");

                if (exportView == null)
                {
                    _ = errors.AppendLine("Cannot create 3D view for NWC export.");
                    return ExportResult.Failure(errors.ToString());
                }

                Configure3DView(uidoc.Document, exportView);

                NavisworksExportOptions nwcOptions = CreateNavisworksOptions(exportView.Id);

                string exportDir = Path.GetDirectoryName(outputFilePath)!;
                string fileName = Path.GetFileNameWithoutExtension(outputFilePath);

                uidoc.Document.Export(exportDir, fileName, nwcOptions);

                if (File.Exists(outputFilePath))
                {
                    logger.LogInformation("NWC export completed");
                    exportFailed = false;
                    return ExportResult.Success(outputFilePath, TimeSpan.Zero);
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
                logger.LogError(ex, "NWC export failed");
                _ = errors.AppendLine($"NWC export exception: {ex.Message}");
                return ExportResult.Failure(errors.ToString());
            }
            finally
            {
                // M0.4: Если создали временный 3D-вид, а экспорт упал — удаляем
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

            // M3.5: doc.CollectElements() вместо ручного FilteredElementCollector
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

        private (View3D? view, bool wasCreated) GetOrCreate3DView(Document doc, string viewName)
        {
            View3D? existing3DView = new FilteredElementCollector(doc)
                .OfClass(typeof(View3D))
                .Cast<View3D>()
                .FirstOrDefault(v => v.Name.Equals(viewName, StringComparison.OrdinalIgnoreCase));

            if (existing3DView != null)
            {
                logger.LogDebug("Using existing 3D view '{ViewName}'", viewName);
                return (existing3DView, false);
            }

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
    }
}
