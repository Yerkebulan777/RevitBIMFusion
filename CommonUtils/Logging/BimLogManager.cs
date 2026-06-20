using System.Collections.Concurrent;
using System.IO;

namespace CommonUtils.Logging;

/// <summary>Фасад для управления жизненным циклом логгеров.</summary>
public static class BimLogManager
{
    private static readonly object InitLock = new();
    private static BimLogger? _mainLogger;
    private static readonly ConcurrentDictionary<string, BimLogger> ModuleLoggers = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, IBimLegacyLogger> LegacyLoggers = new(StringComparer.Ordinal);
    private static int _initialized;

    /// <summary>Имена файлов логов по модулям.</summary>
    public static IReadOnlyList<string> Modules { get; private set; } = Array.Empty<string>();

    /// <summary>Корневая директория для всех лог-файлов.</summary>
    public static string LogDirectory { get; private set; } = string.Empty;

    /// <summary>Настраивает менеджер логов. Безопасно вызывать многократно.</summary>
    public static void Configure(string logDirectory, IReadOnlyList<string> modules)
    {
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory must not be empty.", nameof(logDirectory));
        }

        if (modules is null)
        {
            throw new ArgumentNullException(nameof(modules));
        }

        lock (InitLock)
        {
            Shutdown();

            try
            {
                _ = Directory.CreateDirectory(logDirectory);
            }
            catch (IOException ex)
            {
                Console.WriteLine($"[BimLog] Failed to create log directory '{logDirectory}': {ex.Message}");
            }

            LogDirectory = logDirectory;
            Modules = [.. modules];
            ModuleLoggers.Clear();
            LegacyLoggers.Clear();

            BimLoggerOptions options = BimLoggerOptions.Default;

            foreach (string module in modules)
            {
                string path = Path.Combine(logDirectory, $"{module}.log");
                ModuleLoggers[module] = new BimLogger(path, options);
            }

            string mainPath = Path.Combine(logDirectory, "RevitBIMFusion.log");
            _mainLogger = new BimLogger(mainPath, options);

            _ = Interlocked.Exchange(ref _initialized, 1);
        }
    }

    /// <summary>Возвращает логгер по имени категории.</summary>
    public static BimLogger ResolveLogger(string categoryName)
    {
        foreach (string module in Modules)
        {
            if (categoryName.StartsWith(module + ".", StringComparison.Ordinal) ||
                string.Equals(categoryName, module, StringComparison.Ordinal))
            {
                if (ModuleLoggers.TryGetValue(module, out BimLogger? logger))
                {
                    return logger;
                }
            }
        }

        return GetMain();
    }

    private static BimLogger GetMain()
    {
        if (_mainLogger is null)
        {
            // Defensive: callers may invoke GetLogger before Configure (e.g.
            // static constructors). Fall back to a temp file under the
            // user's documents folder so we never throw from a logger.
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RevitBIMFusion",
                "RevitBIMFusion.log");
            _mainLogger = new BimLogger(fallback);
        }

        return _mainLogger;
    }

    /// <summary>Возвращает NLog-совместимый логгер по имени.</summary>
    public static IBimLegacyLogger GetLogger(string name) => name is null ? throw new ArgumentNullException(nameof(name)) : LegacyLoggers.GetOrAdd(name, key => new BimLegacyLogger(key));

    /// <summary>Сбрасывает и освобождает все логгеры. Идемпотентно.</summary>
    public static void Shutdown()
    {
        if (Interlocked.Exchange(ref _initialized, 0) == 0 && _mainLogger is null && ModuleLoggers.IsEmpty)
        {
            return;
        }

        lock (InitLock)
        {
            ModuleLoggers.Clear();
            _mainLogger = null;
            LegacyLoggers.Clear();
        }
    }
}

/// <summary>Минимальный NLog-совместимый логгер для хука необработанных исключений.</summary>
public interface IBimLegacyLogger
{
    public void Trace(string message, params object?[] args);
    public void Debug(string message, params object?[] args);
    public void Info(string message, params object?[] args);
    public void Warn(string message, params object?[] args);
    public void Warn(Exception exception, string message, params object?[] args);
    public void Error(string message, params object?[] args);
    public void Error(Exception exception, string message, params object?[] args);
    public void Fatal(string message, params object?[] args);
    public void Fatal(Exception exception, string message, params object?[] args);
}

internal sealed class BimLegacyLogger : IBimLegacyLogger
{
    private readonly string _name;

    internal BimLegacyLogger(string name)
    {
        _name = name;
    }

    public void Trace(string message, params object?[] args) => Write(BimLogLevel.Trace, message, args, null);
    public void Debug(string message, params object?[] args) => Write(BimLogLevel.Debug, message, args, null);
    public void Info(string message, params object?[] args) => Write(BimLogLevel.Info, message, args, null);
    public void Warn(string message, params object?[] args) => Write(BimLogLevel.Warn, message, args, null);
    public void Warn(Exception exception, string message, params object?[] args) => Write(BimLogLevel.Warn, message, args, exception);
    public void Error(string message, params object?[] args) => Write(BimLogLevel.Error, message, args, null);
    public void Error(Exception exception, string message, params object?[] args) => Write(BimLogLevel.Error, message, args, exception);
    public void Fatal(string message, params object?[] args) => Write(BimLogLevel.Fatal, message, args, null);
    public void Fatal(Exception exception, string message, params object?[] args) => Write(BimLogLevel.Fatal, message, args, exception);

    private void Write(BimLogLevel level, string message, object?[] args, Exception? exception)
    {
        try
        {
            BimLogger logger = BimLogManager.ResolveLogger(_name);
            string formatted = FormatMessage(message, args);
            logger.Write(DateTime.Now, level, _name, formatted, exception);
        }
        catch (Exception ex)
        {
            // Never throw from a logger — the logging system itself is the
            // last thing we want to crash the host over.
            Console.WriteLine($"[BimLog] Write failed for '{_name}': {ex.Message}");
        }
    }

    private static string FormatMessage(string message, object?[] args)
    {
        if (args is null || args.Length == 0)
        {
            return message ?? string.Empty;
        }

        try
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, message ?? string.Empty, args);
        }
        catch
        {
            return message ?? string.Empty;
        }
    }
}
