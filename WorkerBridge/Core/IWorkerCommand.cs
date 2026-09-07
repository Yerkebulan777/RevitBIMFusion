using Autodesk.Revit.UI;

namespace WorkerBridge.Core;

/// <summary>
/// Headless-команда Worker. Резолвится по <see cref="TaskFile.CommandText"/> без учёта регистра,
/// поэтому WorkerBridge не зависит от модулей, реализующих конкретные команды.
/// </summary>
public interface IWorkerCommand
{
    /// <summary>Код команды в TaskFile.</summary>
    public string CommandText { get; }

    /// <summary>Разбирает TaskFile до открытия документа: имя модели для лога и отложенный запуск.</summary>
    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task);
}

/// <summary>Разобранная команда: имя модели известно до выполнения, само выполнение отложено.</summary>
/// <param name="ModelName">Имя модели для файла лога (<c>LogManager.Initialize</c>).</param>
/// <param name="Run">Выполнение команды в Revit API-контексте.</param>
public sealed record PreparedWorkerCommand(string ModelName, Func<ResultFile> Run);
