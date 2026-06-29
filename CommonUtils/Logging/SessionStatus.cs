namespace CommonUtils.Logging;

/// <summary>Статус последней выполненной команды сессии.</summary>
public static class SessionStatus
{
    /// <summary>Текст статуса последней команды (например, "Done", "Failed") или null, если команда не выполнялась.</summary>
    public static string? Last { get; set; }
}
