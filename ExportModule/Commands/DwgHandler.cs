using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

public sealed class DwgHandler(ExportCoordinator coordinator, ILogger<DwgHandler> logger)
    : ExportSingleHandler(coordinator, logger, ExportType.Dwg);
