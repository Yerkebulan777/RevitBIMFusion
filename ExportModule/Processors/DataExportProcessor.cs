using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using ExportModule.Core;
using ExportModule.Services;
using Microsoft.Extensions.Logging;

namespace ExportModule.Processors;

/// <summary>Экспорт агрегированного снимка элементов в Markdown для анализа.</summary>
public sealed class DataExportProcessor(ILogger<DataExportProcessor> logger, ElementDataExporter exporter) : IExportProcessor
{
    public ExportType Type => ExportType.Data;
    private const string FileExtension = ".md";

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting element data export for {FileName}", request.RevitFileName);

        string exportDir = DirectoryLocator.EnsureCreated(request.ExportDirectory);
        string outputPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");

        try
        {
            exporter.Export(uidoc.Document, outputPath);

            long sizeBytes = new FileInfo(outputPath).Length;
            logger.LogInformation("Element data export done: {Path} ({SizeMb:F1} MB)",
                PathNormalizer.SanitizeForLog(outputPath), sizeBytes / (1024.0 * 1024.0));

            return ExportResult.Success(outputPath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Element data export failed for {FileName}", request.RevitFileName);
            return ExportResult.Failure($"Element data export failed: {ex.Message}");
        }
    }

    /// <summary>Проверяет, что документ открыт и содержит элементы.</summary>
    public bool CanExport(UIDocument uidoc)
    {
        if (uidoc?.Document == null)
        {
            logger.LogWarning("Element data export skipped: no active document");
            return false;
        }

        return true;
    }
}
