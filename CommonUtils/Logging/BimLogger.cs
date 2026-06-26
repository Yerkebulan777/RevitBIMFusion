using Microsoft.Extensions.Logging;
using System.Globalization;
using System.IO;
using System.Text;

namespace CommonUtils.Logging;

/// <summary>Thread-safe file logger. All output goes to a single RevitBIMFusion.log.</summary>
public sealed class BimLogger
{
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private readonly string _filePath;
    private readonly object _lock = new();

    public BimLogger(string filePath, bool overwriteOnInit = true)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path must not be empty.", nameof(filePath));
        }

        _filePath = filePath;

        string dir = Path.GetDirectoryName(filePath) ?? Directory.GetCurrentDirectory();
        _ = Directory.CreateDirectory(dir);

        if (overwriteOnInit)
        {
            try
            {
                File.Delete(filePath);
            }
            catch
            {
                // File locked by reader — append to existing file.
            }
        }
    }

    /// <summary>Writes a session boundary banner to the log file.</summary>
    public void WriteBanner(string text)
    {
        string line = $"══ {text} ══";
        try
        {
            WriteLine(line);
        }
        catch
        {
            // Best-effort logging — never throw from a logger.
        }
    }

    /// <summary>Appends a log record and flushes to disk. Thread-safe.</summary>
    public void Write(DateTime timestamp, LogLevel level, string logger, string message, Exception? exception)
    {
        string line = FormatLine(timestamp, level, logger, message, exception);

        try
        {
            WriteLine(line);
        }
        catch
        {
            // Best-effort logging — never throw from a logger.
        }
    }

    private static string FormatLine(DateTime timestamp, LogLevel level, string logger, string message, Exception? exception)
    {
        var sb = new StringBuilder(256);
        _ = sb.Append(timestamp.ToString(DateFormat, CultureInfo.InvariantCulture));
        _ = sb.Append(' ');
        _ = sb.Append(LevelCode(level));
        _ = sb.Append(' ');
        _ = sb.Append(ShortenLogger(logger));
        _ = sb.Append(": ");
        _ = sb.Append(message ?? string.Empty);

        if (exception is not null)
        {
            _ = sb.Append("\r\n");
            _ = sb.Append(exception.ToString());
        }

        return sb.ToString();
    }

    /// <summary>
    /// Shortens fully-qualified category names for readability.
    /// ExportModule.Services.SheetExportService → ExportModule.SheetExportService
    /// AppServices → AppServices
    /// </summary>
    internal static string ShortenLogger(string logger)
    {
        if (string.IsNullOrEmpty(logger))
        {
            return "?";
        }

        int lastDot = logger.LastIndexOf('.');
        if (lastDot < 0)
        {
            return logger;
        }

        int firstDot = logger.IndexOf('.');
        if (firstDot == lastDot)
        {
            return logger;
        }

        // First segment (module) + last segment (class name)
        return logger.Substring(0, firstDot) + logger.Substring(lastDot);
    }

    private static string LevelCode(LogLevel level) => level switch
    {
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "FTL",
        _ => "INF",
    };

    private void WriteLine(string line)
    {
        lock (_lock)
        {
            try
            {
                File.AppendAllText(_filePath, line + Environment.NewLine, Utf8NoBom);
            }
            catch
            {
                // Disk full, file locked, etc. — best-effort logging only.
            }
        }
    }
}
