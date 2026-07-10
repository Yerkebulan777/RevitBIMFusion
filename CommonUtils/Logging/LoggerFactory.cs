using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>
/// Фабрика логгеров MEL без DI-контейнера.
/// </summary>
public static class LoggerFactory
{
    /// <summary>
    /// Возвращает единственный ILogger категории T.
    /// </summary>
    public static ILogger<T> CreateLogger<T>() where T : class => LoggerAdapter<T>._logger;

    /// <summary>
    /// Возвращает ILogger для явно заданной категории.
    /// </summary>
    public static ILogger CreateLogger(string categoryName)
    {
        return string.IsNullOrWhiteSpace(categoryName)
            ? throw new ArgumentException("Logger category name is required.", nameof(categoryName))
            : (ILogger)new AppLoggerAdapter(categoryName, LogManager.ResolveLogger);
    }

    private sealed class LoggerAdapter<T>(ILogger log) : ILogger<T> where T : class
    {
        internal static readonly ILogger<T> _logger = new LoggerAdapter<T>(new AppLoggerAdapter(typeof(T).FullName ?? typeof(T).Name, LogManager.ResolveLogger));

        // обязательный MEL-адаптер ILogger<T> поверх ILogger
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => log.Log(logLevel, eventId, state, exception, formatter);

        // обязательный MEL-адаптер ILogger<T> поверх ILogger
        public bool IsEnabled(LogLevel logLevel) => log.IsEnabled(logLevel);

        // обязательный MEL-адаптер ILogger<T> поверх ILogger
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => log.BeginScope(state);
    }



}
