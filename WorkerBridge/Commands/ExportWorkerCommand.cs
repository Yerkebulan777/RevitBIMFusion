using Autodesk.Revit.UI;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Экспорт одного формата (PDF/DWG/NWC/IFC/DATA) как headless-команда Worker.</summary>
public sealed class ExportWorkerCommand(ExportType exportType, TaskExecutor executor, ILogger<ExportWorkerCommand> logger) : IWorkerCommand
{
    public string CommandText { get; } = exportType.ToString();

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
    {
        var request = ExportRequest.FromRevitPath(task.FilePath, exportType, revitUsername: application.Application.Username);

        if (request.IsFreshOutputAvailable(task.FilePath, out string outputPath))
        {
            logger.LogInformation("Output already up-to-date: {Path}", outputPath);
            return new PreparedWorkerCommand(request.RevitFileName, () => ResultFile.Done(outputPath));
        }

        return new PreparedWorkerCommand(request.RevitFileName, () => executor.Execute(application, task, request));
    }
}
