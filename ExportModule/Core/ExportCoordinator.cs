using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace ExportModule.Core;

public sealed class ExportCoordinator(IEnumerable<IExportProcessor> processors, ILogger<ExportCoordinator> logger)
{
    private readonly ILogger<ExportCoordinator> _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    private readonly Dictionary<ExportType, IExportProcessor> _processors = processors.ToDictionary(p => p.Type);

    public ExportResult Export(UIDocument uidoc, ExportRequest request)
    {
        if (!_processors.TryGetValue(request.ExportType, out IExportProcessor? processor))
        {
            return ExportResult.Failure($"Processor for {request.ExportType} not found");
        }

        if (!processor.CanExport(uidoc))
        {
            _logger.LogWarning("{ExportType} export skipped: CanExport returned false", request.ExportType);
            return ExportResult.Failure($"{request.ExportType} export skipped: preconditions not met");
        }

        _logger.LogInformation("Starting {ExportType} export for {FileName}", request.ExportType, request.RevitFileName);

        try
        {
            ExportResult result = processor.Execute(uidoc, request);
            return result;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            _logger.LogError(ex, "Export {ExportType} failed", request.ExportType);
            return ExportResult.Failure($"{request.ExportType} export failed: {ex.Message}");
        }
    }



}
