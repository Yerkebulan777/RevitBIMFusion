using Autodesk.Revit.UI;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class BimTaskExecutor(ExportCoordinator exportCoordinator, ILogger<BimTaskExecutor> logger) : IBimTaskExecutor
{
    private static readonly Dictionary<string, ExportType> CommandMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = ExportType.Pdf,
        ["DWG"] = ExportType.Dwg,
        ["NWC"] = ExportType.Nwc,
    };

    public ResultFile Execute(UIDocument uidoc, TaskFile task)
    {
        if (!CommandMap.TryGetValue(task.CommandText, out ExportType exportType))
        {
            logger.LogWarning("Unknown BIM command: {Command}", task.CommandText);
            return ResultFile.Failed(
                $"NotImplemented: {task.CommandText}. See BimPluginContract v0.x \u00a7Commands for supported list.");
        }

        ExportRequest request = ExportRequest.FromDocument(uidoc.Document, openFolderAfterExport: false);
        ExportResult result = exportCoordinator.Export(uidoc, exportType, request);

        if (!result.IsSuccess)
            return ResultFile.Failed(result.Message);

        IReadOnlyList<string> outputFiles = string.IsNullOrEmpty(result.OutputPath)
            ? Array.Empty<string>()
            : new[] { result.OutputPath };

        return new ResultFile { Status = "done", OutputFiles = outputFiles };
    }
}
