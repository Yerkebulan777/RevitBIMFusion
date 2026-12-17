using Autodesk.Revit.UI;
using DrawingExportModule.Core;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

public sealed class ExportWorkerCommand(ExportType exportType, TaskExecutor executor) : IWorkerCommand
{
    public string CommandText => exportType.ToString();

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
    {
        var request = ExportRequest.FromRevitPath(task.FilePath, exportType, application.Application.Username);
        return new PreparedWorkerCommand(request.RevitFileName, () => executor.Execute(application, task, request));
    }
}
