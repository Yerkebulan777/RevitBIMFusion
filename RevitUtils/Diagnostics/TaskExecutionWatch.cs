using Microsoft.Extensions.Logging;

namespace RevitUtils.Diagnostics;

[Obsolete($"Use {nameof(RevitProcessWatchdog)}.")]
public sealed class TaskExecutionWatch : IDisposable
{
    private readonly RevitProcessWatchdog _watchdog;

    public TaskExecutionWatch(ILogger logger)
    {
        _watchdog = new RevitProcessWatchdog(logger);
    }

    // WHY: публичная совместимость для потребителей RevitUtils
    public void Dispose() => _watchdog.Dispose();
}
