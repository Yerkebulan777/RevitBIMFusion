using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Text;

namespace CommonUtils.Logging;

/// <summary>Потокобезопасно пишет записи в единый файл RevitBIMFusion.log.
/// Держит файл открытым на время жизни логгера — Dispose обязателен для освобождения дескриптора.</summary>
public sealed class AppLogger : IDisposable
{
    private readonly object _lock = new();
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss";
    private static readonly Encoding _utf8NoBom = new UTF8Encoding(false);
    private StreamWriter? _writer;
    private bool _disposed;

    public string FilePath { get; }

    public bool HadError { get; private set; }

    public AppLogger(string directory)
    {
        FilePath = directory ?? throw new ArgumentNullException(nameof(directory));
        FileCleaner.DeleteExistsFile(directory);
        _ = DirectoryLocator.EnsureCreated(Path.GetDirectoryName(directory) ?? string.Empty);
    }

    /// <summary>Потокобезопасно записывает сообщение на диск. Ниже LogManager.MinimumLevel — тишина.</summary>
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
            // Сбой журналирования не должен прерывать операцию; сюда логировать нельзя.
        }
        catch (UnauthorizedAccessException)
        {
            // Сбой журналирования не должен прерывать операцию; сюда логировать нельзя.
        }
    }

    /// <summary>Форматирует строку лога в виде: "2024-06-01 12:34:56 INF LoggerName: Message".</summary>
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

    /// <summary>Сокращает полное имя категории до имени класса.</summary>
    private static string ShortenLogger(string logger)
    {
        if (string.IsNullOrEmpty(logger))
        {
            return "?";
        }

        int lastDot = logger.LastIndexOf('.');

        // Последний сегмент полного имени содержит имя класса.
        return lastDot < 0 ? logger : logger[(lastDot + 1)..];
    }

    /// <summary> Возвращает трёхсимвольный код уровня логирования. </summary>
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
                // Ошибка диска не должна прерывать операцию; сюда логировать нельзя.
            }
            catch (UnauthorizedAccessException)
            {
                // Ошибка диска не должна прерывать операцию; сюда логировать нельзя.
            }
        }
    }

    /// <summary>Закрывает файловый дескриптор. Потокобезопасно, идемпотентно.</summary>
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
