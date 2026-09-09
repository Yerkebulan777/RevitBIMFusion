using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DrawingExportModule.Core;
using Microsoft.Extensions.Logging;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Экспорт одного формата (PDF/DWG/NWC/IFC/DATA) как headless-команда Worker.</summary>
public sealed class ExportWorkerCommand(ExportType exportType, TaskExecutor executor, ILogger<ExportWorkerCommand> logger) : IWorkerCommand
{
    public string CommandText => exportType.ToString();

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
    {
        var request = ExportRequest.FromRevitPath(task.FilePath, exportType, application.Application.Username);

        if (request.IsFreshOutputAvailable(task.FilePath, out string outputPath))
        {
            logger.LogInformation("Output already up-to-date: {Path}", outputPath);
            return new PreparedWorkerCommand(request.RevitFileName, () => ResultFile.Done(outputPath));
        }

        string temporaryDirectoryPath = DirectoryLocator.CreateTempDirectory();
        string sourceFileName = Path.GetFileName(task.FilePath);
        string temporaryRevitFilePath = Path.Combine(temporaryDirectoryPath, sourceFileName);

        return new PreparedWorkerCommand(
            request.RevitFileName,
            () => executor.Execute(application, task, request, temporaryRevitFilePath),
            temporaryDirectoryPath);
    }
}
