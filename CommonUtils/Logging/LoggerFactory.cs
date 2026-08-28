using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>
/// Фабрика логгеров MEL без DI-контейнера.
/// </summary>
public static class LoggerFactory
{
    public static ILogger<T> CreateLogger<T>() where T : class => LoggerAdapter<T>.Instance;

    public static ILogger CreateLogger(string categoryName)
    {
        return string.IsNullOrWhiteSpace(categoryName)
            ? throw new ArgumentException("Logger category name is required.", nameof(categoryName))
            : new CategoryLogger(categoryName);
    }

    private sealed class LoggerAdapter<T> : ILogger<T> where T : class
    {
        internal static readonly ILogger<T> Instance = new LoggerAdapter<T>();
        private static readonly string _categoryName = typeof(T).FullName ?? typeof(T).Name;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            LogCore(logLevel, _categoryName, state, exception, formatter);
        }
    }

    private sealed class CategoryLogger : ILogger
    {
        private readonly string _categoryName;

        internal CategoryLogger(string categoryName)
        {
            _categoryName = categoryName;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            LogCore(logLevel, _categoryName, state, exception, formatter);
        }
    }

    private static void LogCore<TState>(LogLevel logLevel, string categoryName, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (logLevel == LogLevel.None || formatter is null)
        {
            return;
        }

        string message = formatter(state, exception);
        if (string.IsNullOrEmpty(message) && exception is null)
        {
            return;
        }

        try
        {
            AppLogger target = LogManager.ResolveLogger();
            target.Write(DateTime.Now, logLevel, categoryName, message, exception);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Логгер не должен прерывать вызывающую операцию.
        }
    }
}
