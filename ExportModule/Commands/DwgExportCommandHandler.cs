using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

public sealed class DwgExportCommandHandler(ExportCoordinator coordinator, ILogger<DwgExportCommandHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Dwg);
