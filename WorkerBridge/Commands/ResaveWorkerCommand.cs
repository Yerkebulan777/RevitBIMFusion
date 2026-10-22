using Autodesk.Revit.UI;
using CommonUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

public sealed class ResaveWorkerCommand(DocumentResaver resaver) : IWorkerCommand
{
    public string CommandText => "RESAVE";

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
    {
        string modelName = Path.GetFileNameWithoutExtension(task.FilePath).TrimUserNameSuffix(application.Application.Username);

        return new PreparedWorkerCommand(modelName, () => resaver.Resave(application, task.FilePath));
    }
}
