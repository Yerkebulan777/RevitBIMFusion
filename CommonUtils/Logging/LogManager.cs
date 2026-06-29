using Microsoft.Extensions.Logging;
using System.IO;

namespace CommonUtils.Logging;

/// <summary>Facade for managing the single log file lifecycle.</summary>
public static class LogManager
{
    private static readonly object _initLock = new();
    private static BimLogger? _logger;
    private static int _initialized;

    /// <summary>Configures the manager. Safe to call multiple times. All output goes to RevitBIMFusion.log.</summary>
    public static void Configure(string logDirectory)
    {
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory must not be empty.", nameof(logDirectory));
        }

        lock (_initLock)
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

            string path = Path.Combine(logDirectory, "RevitBIMFusion.log");
            _logger = new BimLogger(path);

            _ = Interlocked.Exchange(ref _initialized, 1);
        }
    }

    public static BimLogger ResolveLogger(string categoryName)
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

    /// <summary>Disposes the logger. Idempotent.</summary>
    public static void Shutdown()
    {
        if (Interlocked.Exchange(ref _initialized, 0) == 0 && _logger is null)
        {
            return;
        }

        lock (_initLock)
        {
            _logger = null;
        }
    }

    /// <summary>Returns a fallback logger by name for the unhandled-exception hook.</summary>
    public static ILegacyLogger GetLogger(string name) => name is null
        ? throw new ArgumentNullException(nameof(name))
        : new BimLegacyLogger(name);
}

/// <summary>Minimal fallback logger for the unhandled-exception hook.</summary>
public interface ILegacyLogger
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

// WHY: контракт ILegacyLogger (поверхность для хука необработанных исключений без MEL-зависимости)
internal sealed class BimLegacyLogger : ILegacyLogger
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
            BimLogger logger = LogManager.ResolveLogger(_name);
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
