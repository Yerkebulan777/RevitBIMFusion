using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

/// <summary>
/// Handler кнопки «PDF» на риббоне. Делегирует в <see cref="ExportCoordinator"/>
/// с <see cref="ExportType.Pdf"/>. Конкретный процессор (<c>PrinterPdfProcessor</c>)
/// выбирается координатором по типу.
/// </summary>
public sealed class PrinterPdfHandler(ExportCoordinator coordinator, ILogger<PrinterPdfHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Pdf);
