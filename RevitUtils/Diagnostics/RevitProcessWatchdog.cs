using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// <summary>Освобождает Worker от бесконечного ожидания зависшего процесса Revit.</summary>
public sealed class RevitProcessWatchdog : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(30);
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly ILogger _logger;
    private Timer? _timer;

    public RevitProcessWatchdog(ILogger logger)
    {
        _logger = logger;

        if (!_process.Responding)
        {
            _logger.LogCritical("Process is not responding; terminating process");
            _timer = new Timer(OnTimeout, null, _timeout, Timeout.InfiniteTimeSpan);
        }
    }

    public void Dispose() => Interlocked.Exchange(ref _timer, null)?.Dispose();

    private void OnTimeout(object? _)
    {
        Timer? timer = Interlocked.Exchange(ref _timer, null);

        if (timer is not null)
        {
            timer.Dispose();
            _process?.Kill();
            _logger.LogCritical("Task exceeded {Timeout}; terminating process", _timeout);
        }
    }



}
