using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>
/// Фабрика логгеров MEL без DI-контейнера.
/// </summary>
public static class LoggerFactory
{
    public static ILogger<T> CreateLogger<T>() where T : class => FileLogger<T>.Instance;

    public static ILogger CreateLogger(string categoryName)
    {
        return string.IsNullOrWhiteSpace(categoryName)
            ? throw new ArgumentException("Logger category name is required.", nameof(categoryName))
            : new FileLogger<object>(categoryName);
    }

    // Один класс обслуживает и ILogger<T>, и категорийные ILogger: ILogger<T> — только маркер над ILogger.
    private sealed class FileLogger<T>(string _categoryName) : ILogger<T> where T : class
    {
        internal static readonly ILogger<T> Instance = new FileLogger<T>(typeof(T).FullName ?? typeof(T).Name);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => LogManager.IsEnabled(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || formatter is null)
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
                target.Write(DateTime.Now, logLevel, _categoryName, message, exception);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Логгер не должен прерывать вызывающую операцию.
            }
        }
    }
}
