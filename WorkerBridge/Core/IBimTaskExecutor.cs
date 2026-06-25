using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

public interface IBimTaskExecutor
{
    /// <summary>Выполняет BIM-команду. continueOnError читается из task.Options самим исполнителем.</summary>
    public ResultFile Execute(UIApplication application, TaskFile task);
}
