using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>
/// Фабрика логгеров MEL без DI-контейнера.
/// </summary>
public static class LoggerFactory
{
    private static LogProvider? _provider;

    /// <summary>
    /// Инициализирует фабрику. Можно вызывать многократно.
    /// </summary>
    public static void Initialize(bool writeToDebug = false, LogLevel minLevel = LogLevel.Trace)
        => Interlocked.Exchange(ref _provider, new LogProvider(BimLogManager.ResolveLogger, writeToDebug, minLevel));

    /// <summary>
    /// Создаёт или возвращает ILogger категории T (по полному имени типа).
    /// </summary>
    public static ILogger<T> CreateLogger<T>() where T : class
    {
        string categoryName = typeof(T).FullName ?? typeof(T).Name;
        ILogger inner = GetOrCreateInner(categoryName);
        return new LoggerAdapter<T>(inner);
    }

    /// <summary>
    /// Создаёт или возвращает логгер по имени категории.
    /// </summary>
    public static ILogger CreateLogger(string categoryName) => GetOrCreateInner(categoryName);

    /// <summary>
    /// Адаптер обычного ILogger к типизированному ILogger T.
    /// </summary>
    private sealed class LoggerAdapter<T> : ILogger<T> where T : class
    {
        private readonly ILogger _logger;

        internal LoggerAdapter(ILogger inner)
        {
            _logger = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _logger.Log(logLevel, eventId, state, exception, formatter);

        public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            => _logger.BeginScope(state);
    }

    private static ILogger GetOrCreateInner(string categoryName)
    {
        if (_provider is null)
        {
            // Lazy-init с файловым выходом. Это гарантирует ведение журнала.
            // всегда работает, даже если Initialize() не был вызван явно.
            _ = Interlocked.CompareExchange(ref _provider, new LogProvider(BimLogManager.ResolveLogger, writeToDebug: false), null);
        }

        return _provider.CreateLogger(categoryName);
    }



}
