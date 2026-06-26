using Microsoft.Extensions.Logging;
using System.IO;

namespace CommonUtils.Logging;

/// <summary>Facade for managing the single log file lifecycle.</summary>
public static class BimLogManager
{
    private static readonly object InitLock = new();
    private static BimLogger? _logger;
    private static int _initialized;

    /// <summary>Log file directory.</summary>
    public static string LogDirectory { get; private set; } = string.Empty;

    /// <summary>Configures the manager. Safe to call multiple times. All output goes to RevitBIMFusion.log.</summary>
    public static void Configure(string logDirectory)
    {
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory must not be empty.", nameof(logDirectory));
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
            string path = Path.Combine(logDirectory, "RevitBIMFusion.log");
            _logger = new BimLogger(path);

            _ = Interlocked.Exchange(ref _initialized, 1);
        }
    }

    /// <summary>Returns the main logger. Used by MEL provider and legacy logger.</summary>
    public static BimLogger ResolveLogger(string categoryName) => GetMain();

    private static BimLogger GetMain()
    {
        if (_logger is null)
        {
            // Defensive: callers may invoke before Configure (e.g. static constructors).
            // Fall back to a temp file under the user's documents folder.
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RevitBIMFusion",
                "RevitBIMFusion.log");
            _logger = new BimLogger(fallback);
        }

        return _logger;
    }

    /// <summary>Writes a session boundary banner to the log file.</summary>
    public static void WriteBanner(string text)
    {
        try
        {
            GetMain().WriteBanner(text);
        }
        catch
        {
            // Never throw from a logger.
        }
    }

    /// <summary>Disposes the logger. Idempotent.</summary>
    public static void Shutdown()
    {
        if (Interlocked.Exchange(ref _initialized, 0) == 0 && _logger is null)
        {
            return;
        }

        lock (InitLock)
        {
            _logger = null;
        }
    }

    /// <summary>Returns an NLog-compatible logger by name.</summary>
    public static IBimLegacyLogger GetLogger(string name) => name is null
        ? throw new ArgumentNullException(nameof(name))
        : new BimLegacyLogger(name);
}

/// <summary>Minimal NLog-compatible logger for the unhandled-exception hook.</summary>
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

// WHY: контракт IBimLegacyLogger (NLog-совместимая поверхность для хука необработанных исключений)
internal sealed class BimLegacyLogger : IBimLegacyLogger
{
    private readonly string _name;

    internal BimLegacyLogger(string name)
    {
        _name = name;
    }

    public void Trace(string message, params object?[] args) => Write(LogLevel.Trace, message, args, null);
    public void Debug(string message, params object?[] args) => Write(LogLevel.Debug, message, args, null);
    public void Info(string message, params object?[] args) => Write(LogLevel.Information, message, args, null);
    public void Warn(string message, params object?[] args) => Write(LogLevel.Warning, message, args, null);
    public void Warn(Exception exception, string message, params object?[] args) => Write(LogLevel.Warning, message, args, exception);
    public void Error(string message, params object?[] args) => Write(LogLevel.Error, message, args, null);
    public void Error(Exception exception, string message, params object?[] args) => Write(LogLevel.Error, message, args, exception);
    public void Fatal(string message, params object?[] args) => Write(LogLevel.Critical, message, args, null);
    public void Fatal(Exception exception, string message, params object?[] args) => Write(LogLevel.Critical, message, args, exception);

    private void Write(LogLevel level, string message, object?[] args, Exception? exception)
    {
        try
        {
            BimLogger logger = BimLogManager.ResolveLogger(_name);
            string formatted = FormatMessage(message, args);
            logger.Write(DateTime.Now, level, _name, formatted, exception);
        }
        catch (Exception ex)
        {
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
