using Autodesk.Revit.UI;
using ExportModule.Processors;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace ExportModule.Core
{
    /// <summary>
    /// Координатор экспорта - управляет всеми процессорами
    /// </summary>
    public class ExportCoordinator
    {
        private readonly ILogger<ExportCoordinator> _logger;
        private readonly Dictionary<ExportType, IExportProcessor> _processors;

        public ExportCoordinator(ILogger<ExportCoordinator> logger)
        {
            if (logger is null) throw new ArgumentNullException(nameof(logger));
            _logger = logger;
            _processors = new Dictionary<ExportType, IExportProcessor>
            {
#if !REVIT2019
                { ExportType.Pdf, new PdfExportProcessor() },
#endif
                { ExportType.Dwg, new DwgExportProcessor() },
                { ExportType.Nwc, new NwcExportProcessor() }
            };
        }

        /// <summary>
        /// Экспорт в один формат
        /// </summary>
        public ExportResult Export(UIDocument uidoc, ExportType type, ExportRequest request)
        {
            if (!_processors.TryGetValue(type, out IExportProcessor processor))
            {
                return ExportResult.Failure($"Processor for {type} not found");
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
            catch (Exception ex)
            {
                stopwatch.Stop();
                _logger.LogError(ex, "Failed to export {ExportType}", type);
                return ExportResult.Failure($"{type} export failed: {ex.Message}");
            }
        }
    }
}
