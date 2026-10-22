using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

public interface IWorkerCommand
{
    public string CommandText { get; }

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task);
}

public sealed record PreparedWorkerCommand(string ModelName, Func<ResultFile> Run, string? TemporaryDirectoryPath = null);
