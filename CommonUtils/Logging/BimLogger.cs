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
    private readonly long _fileSizeLimit;
    private readonly bool _overwriteOnInit;
    private readonly object _stateLock = new();

    public BimLogger(string filePath, BimLoggerOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path must not be empty.", nameof(filePath));
        }

        options ??= BimLoggerOptions.Default;

        _baseFilePath = filePath;
        _fileSizeLimit = options.FileSizeLimit;
        _overwriteOnInit = options.OverwriteOnInit;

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
    public void Write(DateTime timestamp, BimLogLevel level, string logger, string message, Exception? exception)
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

    private static string FormatLine(DateTime timestamp, BimLogLevel level, string logger, string message, Exception? exception)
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

    private static string LevelCode(BimLogLevel level) => level switch
    {
        BimLogLevel.Trace => "TRC",
        BimLogLevel.Debug => "DBG",
        BimLogLevel.Info => "INF",
        BimLogLevel.Warn => "WRN",
        BimLogLevel.Error => "ERR",
        BimLogLevel.Fatal => "FTL",
        _ => "INF",
    };

    private void WriteLineCore(string line)
    {
        lock (_stateLock)
        {
            // ponytail: truncate in-place when limit exceeded — no rotation/archiving.
            // OverwriteOnInit=true resets logs every session; retention is unnecessary.
            if (_fileSizeLimit > 0 && File.Exists(_baseFilePath))
            {
                long size = new FileInfo(_baseFilePath).Length;
                if (size + Encoding.UTF8.GetByteCount(line) > _fileSizeLimit)
                {
                    try
                    {
                        File.Delete(_baseFilePath);
                    }
                    catch
                    {
                        return;
                    }
                }
            }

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

/// <summary>Уровни логирования, совместимые с NLog.</summary>
public enum BimLogLevel
{
    Trace,
    Debug,
    Info,
    Warn,
    Error,
    Fatal,
}

/// <summary>Параметры настройки логгера.</summary>
public sealed class BimLoggerOptions
{
    public static readonly BimLoggerOptions Default = new();

    /// <summary>Максимальный размер файла (байт). 0 — без ограничения.</summary>
    public long FileSizeLimit { get; init; } = 10L * 1024L * 1024L;

    /// <summary>Очищать файл при инициализации.</summary>
    public bool OverwriteOnInit { get; init; } = true;
}
