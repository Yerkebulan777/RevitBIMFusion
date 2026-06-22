using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace CommonUtils.Logging;

/// <summary>MEL-провайдер, маршрутизирующий записи в BimLogger по имени категории.</summary>
public sealed class BimLogProvider : ILoggerProvider
{
    private readonly ConcurrentDictionary<string, BimMelLogger> _loggers = new(StringComparer.Ordinal);
    private readonly Func<string, BimLogger> _resolve;

    public BimLogProvider()
        : this(BimLogManager.ResolveLogger, writeToDebug: false, minLevel: LogLevel.Trace)
    {
    }

    public BimLogProvider(Func<string, BimLogger> resolve, bool writeToDebug, LogLevel minLevel = LogLevel.Trace)
    {
        _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        WriteToDebug = writeToDebug;
        MinLevel = minLevel;
    }

    /// <summary>Дублировать записи в System.Diagnostics.Debug.</summary>
    public bool WriteToDebug { get; }

    /// <summary>Минимальный уровень логирования.</summary>
    public LogLevel MinLevel { get; }

    public ILogger CreateLogger(string categoryName)
    {
        return categoryName is null
            ? throw new ArgumentNullException(nameof(categoryName))
            : (ILogger)_loggers.GetOrAdd(categoryName, name => new BimMelLogger(name, _resolve, WriteToDebug, MinLevel));
    }

    public void Dispose() => _loggers.Clear();
}

/// <summary>MEL-логгер, делегирующий записи в BimLogger.</summary>
internal sealed class BimMelLogger : ILogger
{
    private readonly string _categoryName;
    private readonly Func<string, BimLogger> _resolve;
    private readonly bool _writeToDebug;
    private readonly LogLevel _minLevel;

    internal BimMelLogger(string categoryName, Func<string, BimLogger> resolve, bool writeToDebug, LogLevel minLevel = LogLevel.Trace)
    {
        _categoryName = categoryName;
        _resolve = resolve;
        _writeToDebug = writeToDebug;
        _minLevel = minLevel;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _minLevel;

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

        DateTime timestamp = DateTime.Now;

        try
        {
            BimLogger target = _resolve(_categoryName);
            target.Write(timestamp, logLevel, _categoryName, message, exception);
        }
        catch
        {
            // Never throw from a logger.
        }

        if (_writeToDebug)
        {
            try
            {
                System.Diagnostics.Debug.WriteLine(
                    exception is null
                        ? $"{timestamp:yyyy-MM-dd HH:mm:ss.ffff zzz} [{logLevel}] {_categoryName}: {message}"
                        : $"{timestamp:yyyy-MM-dd HH:mm:ss.ffff zzz} [{logLevel}] {_categoryName}: {message}\r\n{exception}");
            }
            catch
            {
                // Ignore.
            }
        }
    }
}
