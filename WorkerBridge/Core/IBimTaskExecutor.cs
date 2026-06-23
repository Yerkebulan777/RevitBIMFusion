using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

public interface IBimTaskExecutor
{
    public ResultFile Execute(UIApplication application, TaskFile task, bool stopOnFirstError);
}
