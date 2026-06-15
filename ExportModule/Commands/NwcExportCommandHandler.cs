using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

public sealed class NwcExportCommandHandler(ExportCoordinator coordinator, ILogger<NwcExportCommandHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Nwc);
