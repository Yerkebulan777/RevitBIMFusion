using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>
/// Фабрика логгеров MEL без DI-контейнера.
/// </summary>
public static class LoggerFactory
{
    private static readonly LogProvider Provider = new(BimLogManager.ResolveLogger, writeToDebug: false);

    /// <summary>
    /// Возвращает единственный ILogger категории T.
    /// </summary>
    public static ILogger<T> CreateLogger<T>() where T : class => LoggerAdapter<T>.Instance;

    private sealed class LoggerAdapter<T>(ILogger _logger) : ILogger<T> where T : class
    {
        internal static readonly ILogger<T> Instance = new LoggerAdapter<T>(
            Provider.CreateLogger(typeof(T).FullName ?? typeof(T).Name));

        // WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _logger.Log(logLevel, eventId, state, exception, formatter);

        // WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger
        public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);

        // WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => _logger.BeginScope(state);
    }
}
