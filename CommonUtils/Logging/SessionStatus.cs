using System.Threading;

namespace CommonUtils.Logging;

/// <summary>
/// Статус последней выполненной команды сессии. Записывает исполнитель команды
/// (WorkerBridge), читает хост при останове для финального баннера лога.
/// Живёт в CommonUtils, чтобы не создавать зависимость WorkerBridge → хост
/// и не тянуть ResultStatus (WorkerBridge.Core) в CommonUtils.
/// </summary>
public static class SessionStatus
{
    private static string? _lastStatus;

    /// <summary>Текст статуса последней команды (например, "Done", "Failed") или null, если команда не выполнялась.</summary>
    public static string? Last => Volatile.Read(ref _lastStatus);

    /// <summary>Записывает статус последней команды. Thread-safe.</summary>
    public static void Set(string status)
    {
        if (!string.IsNullOrWhiteSpace(status))
        {
            Volatile.Write(ref _lastStatus, status);
        }
    }
}
