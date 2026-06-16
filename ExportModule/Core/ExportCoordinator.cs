using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.IO;

namespace ExportModule.Core;

public class ExportCoordinator
{
    private readonly ILogger<ExportCoordinator> _logger;
    private readonly Dictionary<ExportType, IExportProcessor> _processors;

    public ExportCoordinator(IEnumerable<IExportProcessor> processors, ILogger<ExportCoordinator> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _processors = [];
        foreach (IExportProcessor processor in processors)
        {
            if (_processors.ContainsKey(processor.Type))
            {
                _logger.LogWarning("Duplicate processor registration for {ExportType}, keeping first", processor.Type);
            }
            else
            {
                _processors[processor.Type] = processor;
            }
        }
    }

    public ExportResult Export(UIDocument uidoc, ExportType type, ExportRequest request)
    {
        if (!_processors.TryGetValue(type, out IExportProcessor? processor))
        {
            return ExportResult.Failure($"Processor for {type} not found");
        }

        if (!processor.CanExport(uidoc))
        {
            _logger.LogWarning("{ExportType} export skipped: CanExport returned false", type);
            return ExportResult.Failure($"{type} export skipped: preconditions not met");
        }

        _logger.LogInformation("Starting {ExportType} export for {FileName}", type, request.RevitFileName);

        try
        {
            ExportResult result = processor.Execute(uidoc, request);

            if (result.IsSuccess && request.OpenFolderAfterExport && !string.IsNullOrEmpty(result.OutputPath))
            {
                // Prefer the output itself if it's a directory (DWG: per-sheet folder,
                // NWC/PDF: a file). If the path is a file, open its parent directory.
                // Fall back to no-op if neither resolves — never pass a file path to
                // OpenFolder (Explorer would try to open the file as a folder).
                string outputPath = result.OutputPath;
                string folderToOpen;
                if (Directory.Exists(outputPath))
                {
                    folderToOpen = outputPath;
                }
                else if (File.Exists(outputPath))
                {
                    folderToOpen = Path.GetDirectoryName(outputPath) ?? outputPath;
                }
                else
                {
                    folderToOpen = Path.GetDirectoryName(outputPath) ?? outputPath;
                }

                if (!string.IsNullOrEmpty(folderToOpen))
                {
                    ExplorerService.OpenFolder(folderToOpen);
                }
            }

            return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Failed to export {ExportType}", type);
            return ExportResult.Failure($"{type} export failed: {ex.Message}");
        }
    }
}
