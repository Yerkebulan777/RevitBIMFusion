using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Text;

namespace CommonUtils.Logging;

public sealed class AppLogger : IDisposable
{
    private readonly object _lock = new();
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly Encoding _utf8NoBom = new UTF8Encoding(false);
    private StreamWriter? _writer;
    private bool _disposed;

    public string FilePath { get; }

    internal bool HadError { get; private set; }

    internal AppLogger(string directory)
    {
        FilePath = directory ?? throw new ArgumentNullException(nameof(directory));
        FileCleaner.DeleteExistsFile(directory);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(directory) ?? string.Empty);
    }


    internal AppLogger(string filePath, StreamWriter? writer)
    {
        FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        _writer = writer;
    }


    internal static bool TryOpenWriter(string filePath, out StreamWriter? writer)
    {
        try
        {
            var stream = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            writer = new StreamWriter(stream, _utf8NoBom) { AutoFlush = true };
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            writer = null;
            return false;
        }
    }

    public void Write(DateTime timestamp, LogLevel level, string logger, string message, Exception? exception)
    {
        if (!LogManager.IsEnabled(level))
        {
            return;
        }

        if (level is LogLevel.Error or LogLevel.Critical)
        {
            HadError = true;
        }

        string line = FormatLine(timestamp, level, logger, message, exception);

        try
        {
            WriteLine(line);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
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

    private static string ShortenLogger(string logger)
    {
        if (string.IsNullOrEmpty(logger))
        {
            return "?";
        }

        int lastDot = logger.LastIndexOf('.');

        return lastDot < 0 ? logger : logger[(lastDot + 1)..];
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
            if (_disposed)
            {
                return;
            }

            try
            {
                _writer ??= new StreamWriter(FilePath, append: true, _utf8NoBom) { AutoFlush = true };
                _writer.WriteLine(line);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }
}
