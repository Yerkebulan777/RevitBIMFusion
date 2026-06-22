using Microsoft.Extensions.Logging;
using System.Globalization;
using System.IO;
using System.Text;

namespace CommonUtils.Logging;

/// <summary>Потокобезопасный файловый логгер.</summary>
public sealed class BimLogger
{
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss.ffff zzz";
    private const string ExceptionNewlineToken = "\r\n";

    private readonly string _baseFilePath;
    private readonly bool _overwriteOnInit;
    private readonly object _stateLock = new();

    public BimLogger(string filePath, bool overwriteOnInit = true)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path must not be empty.", nameof(filePath));
        }

        _baseFilePath = filePath;
        _overwriteOnInit = overwriteOnInit;

        string dir = Path.GetDirectoryName(filePath) ?? Directory.GetCurrentDirectory();
        _ = Directory.CreateDirectory(dir);

        if (_overwriteOnInit)
        {
            try
            {
                File.Delete(_baseFilePath);
            }
            catch
            {
                // File locked by reader — append to existing file.
            }
        }
    }

    /// <summary>Дописывает строку лога и сбрасывает её на диск. Потокобезопасно.</summary>
    public void Write(DateTime timestamp, LogLevel level, string logger, string message, Exception? exception)
    {
        string line = FormatLine(timestamp, level, logger, message, exception);

        try
        {
            WriteLineCore(line);
        }
        catch
        {
            // Best-effort logging — never throw from a logger.
        }
    }

    private static string FormatLine(DateTime timestamp, LogLevel level, string logger, string message, Exception? exception)
    {
        var sb = new StringBuilder(160);
        _ = sb.Append(timestamp.ToString(DateFormat, CultureInfo.InvariantCulture));
        _ = sb.Append(" [");
        _ = sb.Append(LevelCode(level));
        _ = sb.Append("] ");
        _ = sb.Append(logger);
        _ = sb.Append(": ");
        _ = sb.Append(message ?? string.Empty);

        if (exception is not null)
        {
            _ = sb.Append(ExceptionNewlineToken);
            _ = sb.Append(exception.ToString());
        }

        return sb.ToString();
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

    private void WriteLineCore(string line)
    {
        lock (_stateLock)
        {
            try
            {
                File.AppendAllText(_baseFilePath, line + Environment.NewLine,
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
            catch
            {
                // Disk full, file locked, etc. — best-effort logging only.
            }
        }
    }
}
