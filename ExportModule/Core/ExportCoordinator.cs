using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace ExportModule.Core
{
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
                return ExportResult.Failure($"Processor for {type} not found");

            if (!processor.CanExport(uidoc))
            {
                bool anyProcessorCanExport = _processors.Values
                    .Where(p => !ReferenceEquals(p, processor))
                    .Any(p => p.CanExport(uidoc));

                if (!anyProcessorCanExport)
                {
                    _logger.LogWarning("Export skipped: no registered processor can export the active document");
                    return ExportResult.Failure("Export skipped: no processor can export the active document");
                }

                _logger.LogWarning("{ExportType} export skipped: CanExport returned false", type);
                return ExportResult.Failure($"{type} export skipped: preconditions not met");
            }

            _logger.LogInformation("Starting {ExportType} export for {FileName}", type, request.RevitFileName);

            Stopwatch stopwatch = Stopwatch.StartNew();

            try
            {
                ExportResult result = processor.Execute(uidoc, request);
                stopwatch.Stop();
                _logger.LogInformation("{ExportType} export completed in {ElapsedMinutes:F2} min", type, stopwatch.Elapsed.TotalMinutes);
                return result;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                stopwatch.Stop();
                _logger.LogError(ex, "Failed to export {ExportType}", type);
                return ExportResult.Failure($"{type} export failed: {ex.Message}");
            }
        }
    }
}
