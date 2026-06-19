using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace CommonUtils.Logging;

/// <summary>
/// Static factory that creates <see cref="ILogger{T}"/> instances without a DI container.
/// Uses <see cref="BimLogProvider"/> under the hood — logs are written to the same
/// per-module rolling files configured by <see cref="BimLogManager.Configure"/>.
/// </summary>
/// <remarks>
/// Replaces <c>ILoggerFactory</c> / MEL DI for environments that want to avoid the
/// DI container while keeping the standard <see cref="ILogger{T}"/> surface.
/// Call <see cref="Initialize"/> once at startup (after <see cref="BimLogManager.Configure"/>)
/// to enable debug-output logging (DEBUG builds).
/// </remarks>
public static class AppLoggerFactory
{
    private static BimLogProvider? _provider;
    private static LogLevel _minLevel = LogLevel.Trace;
    private static readonly ConcurrentDictionary<string, ILogger> LoggerCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Initialises the factory. Can be called multiple times — subsequent calls
    /// replace the underlying provider, which is safe because the provider owns
    /// no state beyond the per-category cache (which is rebuilt). If not called,
    /// defaults to file-only logging without debug output.
    /// </summary>
    /// <param name="writeToDebug">When <c>true</c>, log records also go to <c>System.Diagnostics.Debug</c>.</param>
    /// <param name="minLevel">Minimum log level to emit. Default <see cref="LogLevel.Trace"/>.</param>
    public static void Initialize(bool writeToDebug = false, LogLevel minLevel = LogLevel.Trace)
    {
        _minLevel = minLevel;
        LoggerCache.Clear();
        _ = Interlocked.Exchange(ref _provider, new BimLogProvider(BimLogManager.ResolveLogger, writeToDebug, minLevel));
    }

    /// <summary>
    /// Creates or retrieves an <see cref="ILogger{T}"/> whose category name is
    /// the full type name of <typeparamref name="T"/>.
    /// </summary>
    public static ILogger<T> CreateLogger<T>() where T : class
    {
        string categoryName = typeof(T).FullName ?? typeof(T).Name;
        ILogger inner = GetOrCreateInner(categoryName);
        return new LoggerAdapter<T>(inner);
    }

    /// <summary>
    /// Creates or retrieves an <see cref="ILogger"/> for the given category name.
    /// </summary>
    public static ILogger CreateLogger(string categoryName) => GetOrCreateInner(categoryName);

    private static ILogger GetOrCreateInner(string categoryName)
    {
        if (_provider is null)
        {
            // Lazy-init with file-only (no debug output). This ensures logging
            // always works even if Initialize() was not called explicitly.
            _ = Interlocked.CompareExchange(ref _provider,
                new BimLogProvider(BimLogManager.ResolveLogger, writeToDebug: false),
                null);
        }

        return LoggerCache.GetOrAdd(categoryName, name => _provider.CreateLogger(name));
    }

    /// <summary>
    /// Adapter that wraps a plain <see cref="ILogger"/> as <see cref="ILogger{T}"/>.
    /// <see cref="ILogger{T}"/> is a marker interface that extends <see cref="ILogger"/>;
    /// this adapter simply delegates all calls.
    /// </summary>
    private sealed class LoggerAdapter<T> : ILogger<T> where T : class
    {
        private readonly ILogger _inner;

        internal LoggerAdapter(ILogger inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _inner.Log(logLevel, eventId, state, exception, formatter);

        public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => _inner.BeginScope(state);
    }
}
