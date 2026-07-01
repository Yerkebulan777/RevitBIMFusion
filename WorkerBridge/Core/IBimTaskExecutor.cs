using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

public interface IBimTaskExecutor
{
    /// <summary>Выполняет BIM-команду.</summary>
    public ResultFile Execute(UIApplication application, TaskFile task);
}
