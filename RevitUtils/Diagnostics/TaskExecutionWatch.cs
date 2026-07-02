using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// <summary>Завершает процесс после непрерывного простоя дольше таймаута.</summary>
public sealed class TaskExecutionWatch : IDisposable
{
    private const int MinimumCpuPercent = 10;
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan _sampleInterval = TimeSpan.FromSeconds(10);

    private readonly object _sync = new();
    private readonly ILogger _logger;
    private readonly Process _process;
    private readonly TimeSpan _timeout;
    private readonly Timer _timer;
    private readonly Stopwatch _idleTime = Stopwatch.StartNew();
    private readonly Stopwatch _sampleTime = Stopwatch.StartNew();
    private TimeSpan _lastCpuTime;
    private bool _disposed;

    public TaskExecutionWatch(ILogger logger, TimeSpan? timeout = null)
    {
        _logger = logger;
        _timeout = timeout ?? _defaultTimeout;
        _process = Process.GetCurrentProcess();
        _lastCpuTime = _process.TotalProcessorTime;
        _timer = new Timer(CheckProcess, null, _sampleInterval, _sampleInterval);

        _logger.LogInformation(
            "Task execution watch started: idle timeout={Timeout}, minimum CPU load={MinimumCpuPercent}% of one core",
            _timeout,
            MinimumCpuPercent);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer.Dispose();
            _process.Dispose();
        }
    }

    internal static bool IsProcessLoaded(TimeSpan cpuTimeDelta, TimeSpan sampleDuration) =>
        sampleDuration > TimeSpan.Zero
        && cpuTimeDelta.Ticks >= sampleDuration.Ticks * MinimumCpuPercent / 100;

    private void CheckProcess(object? _)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            TimeSpan cpuTime = _process.TotalProcessorTime;
            bool isLoaded = IsProcessLoaded(cpuTime - _lastCpuTime, _sampleTime.Elapsed);
            _lastCpuTime = cpuTime;
            _sampleTime.Restart();

            if (isLoaded)
            {
                _idleTime.Restart();
                return;
            }

            if (_idleTime.Elapsed < _timeout)
            {
                return;
            }

            _disposed = true;
            _timer.Dispose();
            _logger.LogCritical(
                "Task process stayed below {MinimumCpuPercent}% CPU for {Timeout}; terminating process",
                MinimumCpuPercent,
                _timeout);
            _process.Kill();
        }
    }
}
