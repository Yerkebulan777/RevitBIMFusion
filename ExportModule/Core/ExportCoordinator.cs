using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace ExportModule.Core;

public class ExportCoordinator
{
    private readonly ILogger<ExportCoordinator> _logger;
    private readonly Dictionary<ExportType, IExportProcessor> _processors;

    public ExportCoordinator(IEnumerable<IExportProcessor> processors, ILogger<ExportCoordinator> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        // ponytail: AppServices собирает массив как литерал — дубликат невозможен, ToDictionary fail-fast.
        _processors = processors.ToDictionary(p => p.Type);
    }

    public ExportResult Export(UIDocument uidoc, ExportRequest request)
    {
        if (!_processors.TryGetValue(request.Type, out IExportProcessor? processor))
        {
            return ExportResult.Failure($"Processor for {request.Type} not found");
        }

        if (!processor.CanExport(uidoc))
        {
            _logger.LogWarning("{ExportType} export skipped: CanExport returned false", request.Type);
            return ExportResult.Failure($"{request.Type} export skipped: preconditions not met");
        }

        _logger.LogInformation("Starting {ExportType} export for {FileName}", request.Type, request.RevitFileName);

        try
        {
            ExportResult result = processor.Execute(uidoc, request);

            if (result.IsSuccess && !string.IsNullOrEmpty(result.OutputPath))
            {
                // Для файла открываем родительскую папку, для папки — её саму.
                string outputPath = result.OutputPath;
                string folderToOpen = Directory.Exists(outputPath)
                    ? outputPath
                    : Path.GetDirectoryName(outputPath) ?? string.Empty;

                if (!string.IsNullOrEmpty(folderToOpen))
                {
                    ExplorerService.OpenFolder(folderToOpen);
                }
            }

            return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Проброс сохраняет исходный стек для ResultFile.ErrorDetails.
            _logger.LogError(ex, "Export {ExportType} failed", request.Type);
            throw;
        }
    }
}
