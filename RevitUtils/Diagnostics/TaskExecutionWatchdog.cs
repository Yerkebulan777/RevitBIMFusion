using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Microsoft.Extensions.Logging;
using System.Diagnostics;

namespace RevitUtils.Diagnostics;

/// <summary>
/// Watchdog для зависшего экспорта: завершает Revit-процесс, если событие
/// <see cref="UIApplication.Idling"/> не откачивалось дольше таймаута. Idling не
/// стреляет во время синхронных блокирующих вызовов Revit API (открытие модели,
/// печать, экспорт), поэтому отсутствие Idling — надёжный сигнал зависания:
/// либо завис сам API-вызов, либо открыт неотклоняемый модальный диалог. Завершение
/// процесса повторяет прецедент
/// <see cref="RevitUtils.Helpers.RevitFileHelper.CloseRevitApplication"/> (Kill).
///
/// Реализация — один <see cref="System.Threading.Timer"/>: взводится на таймаут при
/// создании, каждое Idling сбрасывает отсчёт через <see cref="Timer.Change"/>, если
/// за таймаут Idling не было — срабатывает callback и убивает процесс. Отдельный
/// поток отмены/teardown не нужен: задача выполняется автономно на сервере без
/// участия пользователя, а при возврате команды процесс всё равно завершается.
/// </summary>
public sealed class TaskExecutionWatchdog : IDisposable
{
    private static readonly TimeSpan _defaultTimeout = TimeSpan.FromMinutes(15);

    private readonly UIApplication _application;
    private readonly ILogger _logger;
    private readonly TimeSpan _timeout;
    private readonly Timer _timer;
    private volatile bool _disposed;

    public TaskExecutionWatchdog(UIApplication application, ILogger logger, TimeSpan? timeout = null)
    {
        _application = application;
        _logger = logger;
        _timeout = timeout ?? _defaultTimeout;

        // Одноразовый (period = Infinite): сработает через _timeout, если Idling не сбросит отсчёт.
        _timer = new Timer(OnTimeout, null, _timeout, Timeout.InfiniteTimeSpan);
        _application.Idling += OnIdling;
        _logger.LogInformation("Task execution watchdog armed: timeout={Timeout}", _timeout);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _application.Idling -= OnIdling;
        _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _timer.Dispose();
    }

    private void OnIdling(object? sender, IdlingEventArgs args)
    {
        // Heartbeat: отложить срабатывание одноразового таймера на _timeout с этой точки.
        _timer.Change(_timeout, Timeout.InfiniteTimeSpan);
    }

    private void OnTimeout(object? state)
    {
        if (_disposed)
        {
            return;
        }

        _logger.LogCritical(
            "Task exceeded watchdog timeout: no Revit Idling activity for {Timeout}; terminating process",
            _timeout);

        // best-effort: отписаться перед Kill, чтобы не получить событие в момент завершения.
        try
        {
            _application.Idling -= OnIdling;
        }
        catch
        {
            // Игнорируем — процесс всё равно будет убит ниже.
        }

        // Дать синхронному File.AppendAllText (AppLogger) сбросить запись LogCritical.
        Thread.Sleep(100);

        Process.GetCurrentProcess().Kill();
    }
}
