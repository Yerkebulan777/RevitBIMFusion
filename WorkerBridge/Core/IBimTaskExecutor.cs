using Autodesk.Revit.UI;
using ExportModule.Core;

namespace WorkerBridge.Core;

public interface IBimTaskExecutor
{
    /// <summary>Выполняет BIM-команду. При переданном <paramref name="request"/> использует его вместо повторной сборки из пути.</summary>
    public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest? request = null);
}
