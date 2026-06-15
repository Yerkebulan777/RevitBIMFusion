using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

#if !REVIT2019
public sealed class PdfExportCommandHandler(ExportCoordinator coordinator, ILogger<PdfExportCommandHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Pdf);
#endif
