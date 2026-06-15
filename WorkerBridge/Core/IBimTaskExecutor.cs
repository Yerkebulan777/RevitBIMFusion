using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

public interface IBimTaskExecutor
{
    ResultFile Execute(UIDocument uidoc, TaskFile task);
}
