using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// Один периодический таймер копит простой.</summary>
public sealed class RevitProcessWatchdog : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan _pollInterval = TimeSpan.FromSeconds(30);
    private readonly Process _process = Process.GetCurrentProcess();
    // Подписка/отписка идут через UIControlledApplication, т.к. конструктор вызывается из
    // Application.OnStartup, где доступен только UIControlledApplication. UIApplication для
    // закрытия захватывается из sender события Idling (это и есть UIApplication).
    private readonly UIControlledApplication _application;
    private UIApplication? _uiApplication;
    private DateTime _lastIdleTickUtc;
    private TimeSpan _accumulatedIdle;
    private readonly ILogger _logger;
    private readonly Timer _timer;


    public RevitProcessWatchdog(UIControlledApplication application, ILogger logger)
    {
        _logger = logger;
        _application = application;
        _application.Idling += OnIdling;
        _timer = new Timer(OnPoll, null, _pollInterval, _pollInterval);
    }

    // Событие Idling — только сигнал, что Revit простаивает. Логика решения в OnPoll.
    // sender события Idling — это UIApplication; захватываем его для штатного закрытия.
    private void OnIdling(object? sender, EventArgs _)
    {
        if (_uiApplication is null && sender is UIApplication uiApp)
        {
            _uiApplication = uiApp;
        }

        _lastIdleTickUtc = DateTime.UtcNow;
    }


    private void OnPoll(object? _)
    {
        TimeSpan idleTicksSinceLastPoll = DateTime.UtcNow - _lastIdleTickUtc;
        if (idleTicksSinceLastPoll < _pollInterval && _process.Responding)
        {
            _accumulatedIdle += _pollInterval;
            if (_accumulatedIdle > _timeout)
            {
                // Если накопленный простой превышает таймаут, то закрываем Revit.
                _logger.LogCritical("Revit idle + responding exceeded {Timeout}; terminating process", _timeout);
                RevitFileHelper.CloseRevitApplication(_uiApplication, _process);
            }
        }
        else
        {
            Reset("Revit resumed work");
        }
    }


    private void Reset(string reason)
    {
        _accumulatedIdle = TimeSpan.Zero;
        _logger.LogDebug("Watchdog reset: {Reason}", reason);
    }


    public void Dispose()
    {
        _timer?.Dispose();
        _application.Idling -= OnIdling;
    }



}
