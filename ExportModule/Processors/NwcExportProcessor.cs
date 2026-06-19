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
    DirectoryService directoryService) : SheetProcessorBase(directoryService)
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
    /// <remarks>
    /// По code-structure: оркестрация шагов (что и в каком порядке) — здесь.
    /// Конкретные механики (создание вида, настройка, экспорт, очистка) — в
    /// приватных сервисных блоках с явными параметрами и возвратами.
    /// </remarks>
    public override ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        _logger.LogInformation("Starting NWC export for {FileName}", request.RevitFileName);

        // Шаг 1: Подготовить директорию экспорта
        string exportDir = _directoryService.EnsureCreated(
            Path.Combine(request.BaseExportDirectory, FolderName));

        // Шаг 2: Получить или создать 3D-вид для NWC
        NwcViewContext viewCtx = Prepare3DView(uidoc.Document);
        if (viewCtx.View is null)
        {
            return ExportResult.Failure("Cannot create 3D view for NWC export.");
        }

        // Шаг 3: Выполнить NWC-экспорт
        string outputPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");
        NwcExportResult exportResult = RunNwcExport(uidoc.Document, viewCtx.View, outputPath);

        // Шаг 4: Очистить временный вид, если экспорт упал
        if (viewCtx.WasCreated && !exportResult.Succeeded && viewCtx.View.IsValidObject)
        {
            CleanupTemporaryView(uidoc.Document, viewCtx.View);
        }

        return exportResult.ToExportResult();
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

    // ────────────────────────────────────────────────────────────────────
    //  Типы данных для явных возвратов
    // ────────────────────────────────────────────────────────────────────

    /// <summary>Результат подготовки 3D-вида.</summary>
    private sealed record NwcViewContext(View3D? View, bool WasCreated);

    /// <summary>Результат NWC-экспорта.</summary>
    private sealed record NwcExportResult(bool Succeeded, string OutputPath, long FileSize)
    {
        public ExportResult ToExportResult() =>
            Succeeded
                ? ExportResultBuilder.FromSingleFile(OutputPath, sheetCount: 1)
                : ExportResult.Failure($"NWC file was not created at {OutputPath}.");
    }

    // ────────────────────────────────────────────────────────────────────
    //  Сервисные блоки
    // ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Находит или создаёт 3D-вид для NWC экспорта. Возвращает контекст
    /// с флагом <c>WasCreated</c> для управления очисткой.
    /// </summary>
    private NwcViewContext Prepare3DView(Document doc)
    {
        const string viewName = "3DNavisView";

        (View3D? view, bool wasCreated) = FindOrCreate3DView(doc, viewName);
        if (view is not null)
        {
            Configure3DView(doc, view);
        }

        return new NwcViewContext(view, wasCreated);
    }

    /// <summary>
    /// Выполняет экспорт в NWC, логирует результат.
    /// </summary>
    private NwcExportResult RunNwcExport(Document doc, View3D view, string outputPath)
    {
        NavisworksExportOptions options = new()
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
            ViewId = view.Id
        };

        string? exportDir = Path.GetDirectoryName(outputPath);
        string fileName = Path.GetFileNameWithoutExtension(outputPath);
        doc.Export(exportDir, fileName, options);

        bool fileExists = File.Exists(outputPath);
        long fileSize = fileExists ? new FileInfo(outputPath).Length : 0;

        if (fileExists)
        {
            _logger.LogInformation("NWC export completed: {Size} bytes", fileSize);
        }

        return new NwcExportResult(fileExists, outputPath, fileSize);
    }

    /// <summary>
    /// Находит или создаёт 3D-вид. Флаг <c>wasCreated</c> указывает,
    /// что вид был создан (а не найден существующий).
    /// </summary>
    private (View3D? view, bool wasCreated) FindOrCreate3DView(Document doc, string viewName)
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
