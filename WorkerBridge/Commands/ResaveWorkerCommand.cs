using Autodesk.Revit.UI;
using CommonUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace WorkerBridge.Commands;

/// <summary>Команда `RESAVE`: пересохранение `.rvt` как новой центральной модели со сжатием.</summary>
public sealed class ResaveWorkerCommand(DocumentResaver resaver) : IWorkerCommand
{
    public string CommandText => "RESAVE";

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
    {
        // Fresh-skip отсутствует: RESAVE приводит в порядок сам исходный файл и выполняется всегда.
        string modelName = Path.GetFileNameWithoutExtension(task.FilePath).TrimUserNameSuffix(application.Application.Username);

        return new PreparedWorkerCommand(modelName, () => resaver.Resave(application, task.FilePath));
    }
}
