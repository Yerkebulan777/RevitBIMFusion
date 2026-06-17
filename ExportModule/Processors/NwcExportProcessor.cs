using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;
using RevitUtils.Models;
using System.IO;

namespace ExportModule.Processors;

public sealed class NwcExportProcessor(
    ILogger<NwcExportProcessor> logger,
    DirectoryService directoryService) : SheetProcessorBase(logger, directoryService)
{
    private readonly ILogger<NwcExportProcessor> _logger = logger;
    private readonly DirectoryService _directoryService = directoryService;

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
            string exportDirectory = _directoryService.EnsureCreated(
                Path.Combine(request.BaseExportDirectory, FolderName));

            string outputFilePath = Path.Combine(exportDirectory, $"{request.RevitFileName}{FileExtension}");

            _logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

            (exportView, viewWasCreated) = GetOrCreate3DView(uidoc.Document, "3DNavisView");

            if (exportView == null)
            {
                return ExportResult.Failure("Cannot create 3D view for NWC export.");
            }

            Configure3DView(uidoc.Document, exportView);

            NavisworksExportOptions nwcOptions = CreateNavisworksOptions(exportView.Id);

            string? exportDir = Path.GetDirectoryName(outputFilePath);
            string fileName = Path.GetFileNameWithoutExtension(outputFilePath);

            uidoc.Document.Export(exportDir, fileName, nwcOptions);

            if (File.Exists(outputFilePath))
            {
                long fileSize = new FileInfo(outputFilePath).Length;
                _logger.LogInformation("NWC export completed: {Size} bytes", fileSize);
                exportFailed = false;
                return ExportResult.Success(outputFilePath, TimeSpan.Zero,
                    sheetsCount: 1, outputSizeBytes: fileSize);
            }

            _logger.LogError("NWC file was not created at {Path}", CommonUtils.FileSystem.PathHelper.SanitizeForLog(outputFilePath));
            return ExportResult.Failure($"NWC file was not created at {outputFilePath}.");
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogError(ex, "NWC export failed (Revit)");
            return ExportResult.Failure($"NWC export exception: {ex.Message}");
        }
        catch (IOException ex)
        {
            _logger.LogError(ex, "NWC export failed (IO)");
            return ExportResult.Failure($"NWC export IO error: {ex.Message}");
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
            _logger.LogWarning("NWC export skipped: active document is not available");
            return false;
        }

        // Use GetElementCount() instead of .Any() — it avoids materializing
        // the predicate over the entire document on large models (10-100x faster).
        using FilteredElementCollector collector = uidoc.Document.CollectElements();
        int elementCount = collector
            .WhereElementIsNotElementType()
            .GetElementCount();

        if (elementCount == 0)
        {
            _logger.LogWarning("NWC export skipped: document contains no elements");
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
        using FilteredElementCollector allViews = doc.CollectElements();
        View3D? existing = allViews
            .OfClass<View3D>()
            .Cast<View3D>()
            .FirstOrDefault(v => !v.IsTemplate && v.Name.Equals(viewName, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            _logger.LogDebug("Using existing 3D view '{ViewName}'", viewName);
            return (existing, false);
        }

        try
        {
            View3D created = ViewHelper.Create3DView(doc, viewName, _logger);
            _logger.LogDebug("Created new 3D view '{ViewName}'", viewName);
            return (created, true);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Failed to create 3D view '{ViewName}', falling back to first available", viewName);
            using FilteredElementCollector fallbackViews = doc.CollectElements();
            View3D? fallback = fallbackViews
                .OfClass<View3D>()
                .Cast<View3D>()
                .FirstOrDefault(v => !v.IsTemplate);

            return (fallback, false);
        }
    }

    private void Configure3DView(Document doc, View3D view)
    {
        using Transaction transaction = new(doc, "Configure 3D view for NWC export");
        _ = transaction.Start();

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

            _ = transaction.Commit();
            _logger.LogDebug("Configured 3D view '{ViewName}'", view.Name);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _ = transaction.RollBack();
            _logger.LogWarning(ex, "Failed to configure 3D view '{ViewName}'", view.Name);
        }
    }

    private void HideElementsWithNamePrefix(Document doc, View view, string prefix)
    {
        try
        {
            using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
            // Materialize to List because view.HideElements requires IList<ElementId>
            // and we want a stable snapshot — the collector is lazy and a long
            // enumeration could cross a transaction boundary.
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => e.Name is not null && e.Name.StartsWith(prefix, System.StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return;
            }

            // view.HideElements can throw "cannot modify document in read-only mode"
            // or "element already hidden" — wrap explicitly so a partial failure
            // doesn't abort the surrounding transaction. The caller's transaction
            // (Configure3DView) catches ApplicationException broadly; this narrow
            // catch gives us better diagnostics.
            try
            {
                view.HideElements(elementsToHide);
                _logger.LogDebug("Hidden {Count} elements with name prefix '{Prefix}'", elementsToHide.Count, prefix);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                _logger.LogWarning(ex, "HideElements rejected {Count} elements with name prefix '{Prefix}'; continuing", elementsToHide.Count, prefix);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Failed to enumerate elements for name prefix '{Prefix}'", prefix);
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
            _ = tx.Start();
            _ = doc.Delete(view.Id);
            _ = tx.Commit();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Failed to clean up temporary 3D view");
        }
    }
}
