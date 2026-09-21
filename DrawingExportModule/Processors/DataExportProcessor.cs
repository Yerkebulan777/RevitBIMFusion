using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;

namespace DrawingExportModule.Processors;

/// <summary>Экспорт ФОП общих параметров, затем Markdown-снимка элементов.</summary>
public sealed class DataExportProcessor(ILogger<DataExportProcessor> logger) : IExportProcessor
{
    private readonly ElementDataExporter exporter = new(logger);
    private readonly ProjectParameterFopExporter fopExporter = new(logger);

    public ExportType Type => ExportType.Data;

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        logger.LogInformation("Starting element data export for {FileName}", request.RevitFileName);

        string outputPath = request.OutputFilePath!;
        string fopPath = Path.ChangeExtension(outputPath, ExportRequest.DataFopExtension);
        fopExporter.Export(uidoc.Document, uidoc.Document.Application, fopPath);
        try
        {
            exporter.Export(uidoc.Document, outputPath);
        }
        catch
        {
            FileCleaner.DeleteExistsFile(fopPath, logger, LogLevel.Warning);
            throw;
        }

        long sizeBytes = new FileInfo(outputPath).Length;
        logger.LogInformation("Element data export done: {Path} ({SizeMb:F1} MB)",
            PathNormalizer.SanitizeForLog(outputPath), sizeBytes / (1024.0 * 1024.0));

        return ExportResult.Success(outputPath);
    }
}
