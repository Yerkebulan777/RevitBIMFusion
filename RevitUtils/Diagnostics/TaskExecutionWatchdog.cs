using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Diagnostics;

// WHY: Сохраняет публичную совместимость RevitUtils после переименования.
[Obsolete("Use TaskExecutionWatch.")]
public sealed class TaskExecutionWatchdog : IDisposable
{
    private readonly TaskExecutionWatch _watch;

    public TaskExecutionWatchdog(UIApplication application, ILogger logger, TimeSpan? timeout = null)
    {
        _ = application ?? throw new ArgumentNullException(nameof(application));
        _watch = new TaskExecutionWatch(logger, timeout);
    }

    // WHY: Реализация контракта IDisposable старого публичного типа.
    public void Dispose() => _watch.Dispose();
}
