using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// <summary>Убивает процесс при 30мин непрерывного простоя Revit (Idling) с отвечающим процессом.
/// Один периодический таймер копит простой; сбрасывается при уходе Revit в работу или «не отвечает».</summary>
public sealed class RevitProcessWatchdog : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(30);

    private readonly UIApplication _application;
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly ILogger _logger;
    private readonly Timer _timer;
    private DateTime _lastIdleTickUtc;
    private TimeSpan _accumulatedIdle;
    private bool _disposed;

    public RevitProcessWatchdog(UIApplication application, ILogger logger)
    {
        _application = application;
        _logger = logger;
        _timer = new Timer(OnPoll, null, _pollInterval, _pollInterval);
        _application.Idling += OnIdling;
    }

    // Событие Idling — только сигнал, что Revit простаивает. Логика решения в OnPoll.
    private void OnIdling(object? sender, EventArgs _)
    {
        _lastIdleTickUtc = DateTime.UtcNow;
    }

    private void OnPoll(object? _)
    {
        // Idle-тики прекратились — Revit ушёл работать, сбросить накопленный простой.
        if (DateTime.UtcNow - _lastIdleTickUtc > _pollInterval)
        {
            Reset("Revit resumed work");
            return;
        }

        // Revit простаивает, но процесс не отвечает — не копим, сбрасываем.
        if (!_process.Responding)
        {
            Reset("Revit idle but process not responding");
            return;
        }

        // Простаивает + отвечает — копим непрерывный простой. Arm-лог при переходе 0→non-zero.
        bool wasIdle = _accumulatedIdle > TimeSpan.Zero;
        _accumulatedIdle += _pollInterval;

        if (!wasIdle)
        {
            _logger.LogWarning("Revit idle + responding; arming {Timeout} watchdog", _timeout);
        }

        if (_accumulatedIdle >= _timeout)
        {
            _logger.LogCritical("Revit idle + responding exceeded {Timeout}; terminating process", _timeout);

            try
            {
                _process?.Kill();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                _logger.LogError(ex, "Failed to terminate process");
            }
        }
    }

    private void Reset(string reason)
    {
        if (_accumulatedIdle == TimeSpan.Zero)
        {
            return;
        }

        _accumulatedIdle = TimeSpan.Zero;
        _logger.LogDebug("Watchdog reset: {Reason}", reason);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _application.Idling -= OnIdling;
        _timer.Dispose();
    }
}
