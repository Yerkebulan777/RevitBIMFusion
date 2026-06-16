using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

public sealed class NwcHandler(ExportCoordinator coordinator, ILogger<NwcHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Nwc);
