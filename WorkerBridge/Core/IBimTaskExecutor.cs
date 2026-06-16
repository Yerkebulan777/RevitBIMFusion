using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

public interface IBimTaskExecutor
{
    public ResultFile Execute(UIDocument uidoc, TaskFile task);
}
