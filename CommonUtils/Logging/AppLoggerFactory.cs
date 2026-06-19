using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace CommonUtils.Logging;

/// <summary>Фабрика логгеров MEL без DI-контейнера.</summary>
public static class AppLoggerFactory
{
    private static BimLogProvider? _provider;
    private static LogLevel _minLevel = LogLevel.Trace;
    private static readonly ConcurrentDictionary<string, ILogger> LoggerCache = new(StringComparer.Ordinal);

    /// <summary>Инициализирует фабрику. Можно вызывать многократно.</summary>
    public static void Initialize(bool writeToDebug = false, LogLevel minLevel = LogLevel.Trace)
    {
        _minLevel = minLevel;
        LoggerCache.Clear();
        _ = Interlocked.Exchange(ref _provider, new BimLogProvider(BimLogManager.ResolveLogger, writeToDebug, minLevel));
    }

    /// <summary>Создаёт или возвращает ILogger категории T (по полному имени типа).</summary>
    public static ILogger<T> CreateLogger<T>() where T : class
    {
        string categoryName = typeof(T).FullName ?? typeof(T).Name;
        ILogger inner = GetOrCreateInner(categoryName);
        return new LoggerAdapter<T>(inner);
    }

    /// <summary>Создаёт или возвращает логгер по имени категории.</summary>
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

    /// <summary>Адаптер обычного ILogger к типизированному ILogger T.</summary>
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
