using Autodesk.Revit.UI;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.IO;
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
        if (!string.IsNullOrEmpty(task.ContractVersion))
        {
            string majorVersion = task.ContractVersion.Split('.')[0];
            if (majorVersion != "0")
            {
                logger.LogWarning("Unsupported contract version: {Version}", task.ContractVersion);
                return ResultFile.Failed($"Unsupported contract version: {task.ContractVersion}, supported: 0.x");
            }
        }

        if (!task.FilePath.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Invalid file extension: {Path}", task.FilePath);
            return ResultFile.Failed($"Invalid file: expected .rvt extension, got: {task.FilePath}");
        }

        if (!File.Exists(task.FilePath))
        {
            logger.LogWarning("BIM file not found: {Path}", task.FilePath);
            return ResultFile.Failed($"File not found: {task.FilePath}");
        }

        if (!CommandMap.TryGetValue(task.CommandText, out ExportType exportType))
        {
            logger.LogWarning("Unknown BIM command: {Command}", task.CommandText);
            return ResultFile.Failed(
                $"NotImplemented: {task.CommandText}. See BimPluginContract v0.x \u00a7Commands for supported list.");
        }

        var request = ExportRequest.FromDocument(uidoc.Document, openFolderAfterExport: false);
        ExportResult result = exportCoordinator.Export(uidoc, exportType, request);

        if (!result.IsSuccess)
        {
            return ResultFile.Failed(result.Message);
        }

        IReadOnlyList<string> outputFiles = string.IsNullOrEmpty(result.OutputPath)
            ? Array.Empty<string>()
            : new[] { result.OutputPath };

        return ResultFile.Done(outputFiles);
    }
}
