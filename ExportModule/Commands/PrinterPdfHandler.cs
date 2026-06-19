using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

/// <summary>Хендлер кнопки PDF на риббоне. Делегирует в ExportCoordinator с ExportType.Pdf.</summary>
public sealed class PrinterPdfHandler(ExportCoordinator coordinator, ILogger<PrinterPdfHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Pdf);
