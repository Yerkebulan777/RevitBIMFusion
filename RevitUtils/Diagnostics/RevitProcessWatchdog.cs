using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// Один периодический таймер копит простой.</summary>
public sealed class RevitProcessWatchdog : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan NotRespondingTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);
    private readonly Process _process = Process.GetCurrentProcess();
    private readonly UIControlledApplication _application;
    private UIApplication? _uiApplication;
    private DateTime _lastIdleTickUtc;
    private readonly ThresholdAccumulator _idle = new(Timeout);
    private readonly ThresholdAccumulator _notResponding = new(NotRespondingTimeout);
    private readonly ILogger _logger;
    private readonly Timer _timer;
    private bool _suspended;

    /// <summary>Инстанс на время жизни приложения; создаётся в Application.OnStartup.</summary>
    public static RevitProcessWatchdog? Current { get; private set; }


    public RevitProcessWatchdog(UIControlledApplication application, ILogger logger)
    {
        _logger = logger;
        _application = application;
        _application.Idling += OnIdling;
        _timer = new Timer(OnPoll, null, PollInterval, PollInterval);
        Current = this;
    }

    /// <summary>
    /// Приостанавливает kill-таймер на время заведомо долгой синхронной операции (например, NWC-экспорт),
    /// в течение которой Revit не выкачивает очередь сообщений и Process.Responding будет false непрерывно —
    /// без этого watchdog принял бы легитимную долгую работу за зависание. Вызывающий обязан вызвать Resume().
    /// </summary>
    public void Suspend() => _suspended = true;

    public void Resume()
    {
        _suspended = false;
        _idle.Reset();
        _notResponding.Reset();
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
        if (_suspended)
        {
            return;
        }

        _process.Refresh();

        if (!_process.Responding)
        {
            // Не отвечает — реальное зависание (deadlock/модальный диалог вне UI Automation).
            // Не путать с "занят работой": здесь отдельный, более короткий таймаут на убийство.
            _idle.Reset();
            TimeSpan elapsed = _notResponding.Accumulate(PollInterval);
            _logger.LogWarning("Revit not responding for {Elapsed}", elapsed);

            if (_notResponding.Exceeded)
            {
                _logger.LogCritical("Revit not responding exceeded {Timeout}; terminating process", NotRespondingTimeout);
                RevitFileHelper.CloseRevitApplication(_uiApplication, _process);
            }

            return;
        }

        _notResponding.Reset();

        TimeSpan idleTicksSinceLastPoll = DateTime.UtcNow - _lastIdleTickUtc;
        if (idleTicksSinceLastPoll < PollInterval)
        {
            _idle.Accumulate(PollInterval);
            if (_idle.Exceeded)
            {
                // Если накопленный простой превышает таймаут, то закрываем Revit.
                _logger.LogCritical("Revit idle + responding exceeded {Timeout}; terminating process", Timeout);
                RevitFileHelper.CloseRevitApplication(_uiApplication, _process);
            }
        }
        else
        {
            _idle.Reset();
            _logger.LogDebug("Watchdog reset: Revit resumed work");
        }
    }


    /// <summary>Накопитель длительности состояния с таймаутом на превышение.</summary>
    private sealed class ThresholdAccumulator(TimeSpan threshold)
    {
        private TimeSpan _elapsed;

        public bool Exceeded => _elapsed > threshold;

        public TimeSpan Accumulate(TimeSpan step) => _elapsed += step;

        public void Reset() => _elapsed = TimeSpan.Zero;
    }


    public void Dispose()
    {
        _timer?.Dispose();
        _application.Idling -= OnIdling;

        if (Current == this)
        {
            Current = null;
        }
    }



}
