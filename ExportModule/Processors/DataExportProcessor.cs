using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;

namespace DrawingExportModule.Processors;

/// <summary>Экспорт агрегированного снимка элементов в Markdown для анализа.</summary>
public sealed class DataExportProcessor(ILogger<DataExportProcessor> logger, ElementDataExporter exporter) : IExportProcessor
{
    public ExportType Type => ExportType.Data;

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting element data export for {FileName}", request.RevitFileName);

        string outputPath = request.OutputFilePath!;

        exporter.Export(uidoc.Document, outputPath);

        long sizeBytes = new FileInfo(outputPath).Length;
        logger.LogInformation("Element data export done: {Path} ({SizeMb:F1} MB)",
            PathNormalizer.SanitizeForLog(outputPath), sizeBytes / (1024.0 * 1024.0));

        return ExportResult.Success(outputPath);
    }
}
