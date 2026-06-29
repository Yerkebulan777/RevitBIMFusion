using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>MEL-логгер, делегирующий записи в BimLogger.</summary>
internal sealed class BimMelLogger : ILogger
{
    private readonly string _categoryName;
    private readonly Func<string, BimLogger> _resolve;

    internal BimMelLogger(string categoryName, Func<string, BimLogger> resolve)
    {
        _categoryName = categoryName;
        _resolve = resolve;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        if (formatter is null)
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
            BimLogger target = _resolve(_categoryName);
            target.Write(DateTime.Now, logLevel, _categoryName, message, exception);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Логгер не должен прерывать вызывающую операцию.
        }
    }
}
