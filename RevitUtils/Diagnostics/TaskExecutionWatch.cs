using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// <summary>Завершает отвечающий процесс по фиксированному таймауту.</summary>
public sealed class TaskExecutionWatch : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(30);

    private readonly ILogger _logger;
    private Timer? _timer;

    public TaskExecutionWatch(ILogger logger)
    {
        _logger = logger;

        using var process = Process.GetCurrentProcess();
        _timer = process.Responding
            ? new Timer(OnTimeout, null, _timeout, Timeout.InfiniteTimeSpan)
            : null;
    }

    // Таймер забирает только один поток: Dispose или callback.
    public void Dispose() => Interlocked.Exchange(ref _timer, null)?.Dispose();

    private void OnTimeout(object? _)
    {
        Timer? timer = Interlocked.Exchange(ref _timer, null);

        if (timer is null)
        {
            return;
        }

        timer.Dispose();
        _logger.LogCritical("Task exceeded {Timeout}; terminating process", _timeout);
        Process.GetCurrentProcess().Kill();
    }
}
