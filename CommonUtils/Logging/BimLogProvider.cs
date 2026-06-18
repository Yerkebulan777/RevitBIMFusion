using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>
/// MEL <see cref="ILoggerProvider"/> that routes log records to a
/// <see cref="BimLogger"/> selected from <see cref="BimLogManager"/> based on
/// the category name. Replaces the NLog <c>AddNLog</c> provider.
/// </summary>
/// <remarks>
/// The provider must be added to <c>ILoggingBuilder</c> via the standard
/// <c>AddProvider</c> API. The <see cref="BimLogManager"/> static state
/// must be initialised first (see <c>LoggingExtensions.AddNLogLogging</c>).
/// </remarks>
public sealed class BimLogProvider : ILoggerProvider
{
    private readonly ConcurrentDictionary<string, BimMelLogger> _loggers = new(StringComparer.Ordinal);
    private readonly Func<string, BimLogger> _resolve;
    private readonly bool _writeToDebug;

    public BimLogProvider()
        : this(BimLogManager.ResolveLogger, writeToDebug: false)
    {
    }

    public BimLogProvider(Func<string, BimLogger> resolve, bool writeToDebug)
    {
        _resolve = resolve ?? throw new ArgumentNullException(nameof(resolve));
        _writeToDebug = writeToDebug;
    }

    /// <summary>
    /// When <c>true</c>, log records are also written to
    /// <see cref="System.Diagnostics.Debug.WriteLine(object?)"/> so they show
    /// up in the Visual Studio debugger output. Mirrors NLog's Debug target.
    /// </summary>
    public bool WriteToDebug
    {
        get => _writeToDebug;
    }

    public ILogger CreateLogger(string categoryName)
    {
        if (categoryName is null)
        {
            throw new ArgumentNullException(nameof(categoryName));
        }
        return _loggers.GetOrAdd(categoryName, name => new BimMelLogger(name, _resolve, _writeToDebug));
    }

    public void Dispose()
    {
        _loggers.Clear();
    }
}

/// <summary>
/// MEL <see cref="ILogger"/> implementation that forwards records to a
/// <see cref="BimLogger"/>. Resolves the target <see cref="BimLogger"/> on
/// first write (or when <see cref="BimLogManager.Configure"/> is called
/// again) so re-configuration just works.
/// </summary>
internal sealed class BimMelLogger : ILogger
{
    private readonly string _categoryName;
    private readonly Func<string, BimLogger> _resolve;
    private readonly bool _writeToDebug;

    internal BimMelLogger(string categoryName, Func<string, BimLogger> resolve, bool writeToDebug)
    {
        _categoryName = categoryName;
        _resolve = resolve;
        _writeToDebug = writeToDebug;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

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

        BimLogLevel mapped = MapLevel(logLevel);
        DateTime timestamp = DateTime.Now;

        try
        {
            BimLogger target = _resolve(_categoryName);
            target.Write(timestamp, mapped, _categoryName, message, exception);
        }
        catch
        {
            // Never throw from a logger.
        }

        if (_writeToDebug)
        {
            try
            {
                System.Diagnostics.Debug.WriteLine(BuildDebugLine(timestamp, mapped, _categoryName, message, exception));
            }
            catch
            {
                // Ignore.
            }
        }
    }

    private static string BuildDebugLine(DateTime timestamp, BimLogLevel level, string category, string message, Exception? exception)
    {
        return exception is null
            ? $"{timestamp:yyyy-MM-dd HH:mm:ss.ffff zzz} [{level}] {category}: {message}"
            : $"{timestamp:yyyy-MM-dd HH:mm:ss.ffff zzz} [{level}] {category}: {message}\r\n{exception}";
    }

    private static BimLogLevel MapLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => BimLogLevel.Trace,
        LogLevel.Debug => BimLogLevel.Debug,
        LogLevel.Information => BimLogLevel.Info,
        LogLevel.Warning => BimLogLevel.Warn,
        LogLevel.Error => BimLogLevel.Error,
        LogLevel.Critical => BimLogLevel.Fatal,
        _ => BimLogLevel.Info,
    };

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();
        public void Dispose()
        {
        }
    }
}
