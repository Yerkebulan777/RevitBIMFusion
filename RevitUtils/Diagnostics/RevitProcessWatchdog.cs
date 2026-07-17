using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// <summary>Убивает процесс Revit, если UI-поток не простаивал (нет тиков Idling) дольше таймаута.</summary>
public sealed class RevitProcessWatchdog : IDisposable
{
    public static RevitProcessWatchdog? Current { get; private set; }

    private static readonly TimeSpan _idleTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(30);
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly UIControlledApplication _application;
    private UIApplication? _uiApplication;
    private long _lastIdleTickUtcTicks = DateTime.UtcNow.Ticks;
    private readonly ILogger _logger;
    private readonly Timer _timer;
    private volatile bool _suspended;


    public RevitProcessWatchdog(UIControlledApplication application, ILogger logger)
    {
        Current = this;
        _logger = logger;
        _application = application;
        _application.Idling += OnIdling;
        _timer = new Timer(OnPoll, null, _pollInterval, _pollInterval);
    }

    /// <summary>
    /// Приостанавливает kill-таймер на время заведомо долгой синхронной операции (например, NWC-экспорта),
    /// в течение которой Revit не выкачивает очередь сообщений и Idling не тикает — без этого watchdog принял бы
    /// легитимную долгую работу за зависание. Вызывающий обязан вызвать Resume().
    /// </summary>
    public void Suspend() => _suspended = true;


    public void Resume()
    {
        _suspended = false;
        _ = Interlocked.Exchange(ref _lastIdleTickUtcTicks, DateTime.UtcNow.Ticks);
    }


    // sender события Idling — это UIApplication; захватываем его для штатного закрытия.
    private void OnIdling(object? sender, EventArgs _)
    {
        if (_uiApplication is null && sender is UIApplication uiApp)
        {
            _uiApplication = uiApp;
        }

        Interlocked.Exchange(ref _lastIdleTickUtcTicks, DateTime.UtcNow.Ticks);
    }


    private void OnPoll(object? _)
    {
        if (_suspended == false)
        {
            var lastIdleTickUtc = new DateTime(Interlocked.Read(ref _lastIdleTickUtcTicks), DateTimeKind.Utc);
            if (DateTime.UtcNow - lastIdleTickUtc > _idleTimeout)
            {
                _logger.LogCritical("Revit had no Idling tick for {Timeout}; terminating process", _idleTimeout);
                RevitFileHelper.CloseRevitApplication(_uiApplication, _process);
            }
        }
    }


    public void Dispose()
    {
        _application.Idling -= OnIdling;

        _timer?.Dispose();

        if (Current == this)
        {
            Current = null;
        }
    }



}
