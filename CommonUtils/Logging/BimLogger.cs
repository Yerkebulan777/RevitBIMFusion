using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.IO;
using System.Text;

namespace CommonUtils.Logging;

/// <summary>Thread-safe file logger. All output goes to a single RevitBIMFusion.log.</summary>
public sealed class BimLogger
{
    private readonly string? _filePath;
    private readonly object _lock = new();
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly Encoding _utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public BimLogger(string filePath, bool overwriteOnInit = true)
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));

        if (overwriteOnInit)
        {
            PathHelper.DeleteExistsFile(filePath);
        }

        _ = PathHelper.EnsureCreated(Path.GetDirectoryName(filePath));
    }

    /// <summary>
    /// Appends a log record and flushes to disk. Thread-safe.
    /// </summary>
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
    /// Shortens fully-qualified category names to the class name (last segment).
    /// ExportModule.Services.SheetExportService → SheetExportService
    /// AppServices → AppServices
    /// Имена классов-логгеров в проекте уникальны, поэтому модульная приставка не нужна.
    /// </summary>
    internal static string ShortenLogger(string logger)
    {
        if (string.IsNullOrEmpty(logger))
        {
            return "?";
        }

        int lastDot = logger.LastIndexOf('.');

        // Last segment = class name. No dot → already a short name.
        return lastDot < 0 ? logger : logger.Substring(lastDot + 1);
    }

    private static string LevelCode(LogLevel level) => level switch
    {
        LogLevel.Information => "INF",
        LogLevel.Warning => "WRN",
        LogLevel.Trace => "TRC",
        LogLevel.Debug => "DBG",
        LogLevel.Error => "ERR",
        LogLevel.Critical => "FTL",
        _ => "DBG",
    };

    private void WriteLine(string line)
    {
        lock (_lock)
        {
            try
            {
                File.AppendAllText(_filePath, line + Environment.NewLine, _utf8NoBom);
            }
            catch
            {
                // Disk full, file locked, etc. — best-effort logging only.
            }
        }
    }
}
