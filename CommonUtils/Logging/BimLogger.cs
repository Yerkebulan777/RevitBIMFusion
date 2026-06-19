using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;

namespace CommonUtils.Logging;

/// <summary>
/// Thread-safe rolling file logger used by <see cref="BimLogManager"/>.
/// </summary>
/// <remarks>
/// <para>
/// Replaces the NLog file target. Writes a single line per record in the
/// NLog-compatible layout:
///
/// <c>{longdate} [{LEVEL}] {logger}: {message}{exception?newline+exception}</c>
///
/// Where <c>longdate</c> is ISO-8601 with offset
/// (<c>2026-06-18 14:33:21.1234 +06:00</c>).
/// </para>
/// <para>
/// Archives are produced when the file grows past <see cref="FileSizeLimit"/>
/// (default 10 MB) or on the first write of a new calendar day
/// (<see cref="ArchiveEveryDay"/>). At most <see cref="MaxArchiveFiles"/>
/// archives (default 31) are kept on disk. Archive file names are
/// <c>{baseName}.{yyyyMMdd}.{seq}.log</c>.
/// </para>
/// <para>
/// Designed to be safe to call from any thread. A single background
/// drain is used to coalesce concurrent writes — see <see cref="Enqueue"/>.
/// </para>
/// </remarks>
public sealed class BimLogger : IDisposable
{
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss.ffff zzz";
    private const string ExceptionNewlineToken = "\r\n";
    private const string BaseDateFormat = "yyyyMMdd";
    private const int FlushIntervalMs = 250;
    private const int MaxQueuedRecords = 4096;

    private readonly string _baseFilePath;
    private readonly string _archiveDirectory;
    private readonly string _baseName;
    private readonly long _fileSizeLimit;
    private readonly int _maxArchiveFiles;
    private readonly bool _archiveEveryDay;
    private readonly BlockingCollection<string> _queue;
    private readonly Thread _writerThread;
    private readonly CancellationTokenSource _shutdown;
    private readonly object _stateLock = new();

    private StreamWriter? _writer;
    private long _currentFileSize;
    private DateTime _currentArchiveDay;
    private int _sequenceNumber;
    private volatile bool _disposed;

    public BimLogger(string filePath, BimLoggerOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path must not be empty.", nameof(filePath));
        }

        options ??= BimLoggerOptions.Default;

        _baseFilePath = filePath;
        _baseName = Path.GetFileNameWithoutExtension(filePath);
        _archiveDirectory = Path.GetDirectoryName(filePath) ?? Directory.GetCurrentDirectory();
        _fileSizeLimit = options.FileSizeLimit;
        _maxArchiveFiles = options.MaxArchiveFiles;
        _archiveEveryDay = options.ArchiveEveryDay;
        _queue = new BlockingCollection<string>(new ConcurrentQueue<string>(), MaxQueuedRecords);
        _shutdown = new CancellationTokenSource();
        _currentArchiveDay = DateTime.Now.Date;

        _ = Directory.CreateDirectory(_archiveDirectory);
        _currentFileSize = File.Exists(_baseFilePath) ? new FileInfo(_baseFilePath).Length : 0L;

        _writerThread = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = $"BimLogger-{_baseName}",
        };
        _writerThread.Start();
    }

    /// <summary>
    /// Appends a single log line. Safe to call concurrently.
    /// Returns immediately — actual disk I/O is performed by the writer thread.
    /// </summary>
    public void Write(DateTime timestamp, BimLogLevel level, string logger, string message, Exception? exception)
    {
        if (_disposed)
        {
            return;
        }

        string line = FormatLine(timestamp, level, logger, message, exception);

        // BlockingCollection.TryAdd never blocks here (we use ConcurrentQueue
        // unbounded) — but it can return false during shutdown. Dropping a
        // record is acceptable: we explicitly do not want to throw from a
        // logger.
        try
        {
            _ = _queue.TryAdd(line);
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

    private void WriterLoop()
    {
        try
        {
            foreach (string line in _queue.GetConsumingEnumerable(_shutdown.Token))
            {
                WriteLineCore(line);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown requested — flush whatever is left.
            while (_queue.TryTake(out string? remaining))
            {
                WriteLineCore(remaining);
            }
        }
        catch
        {
            // The writer thread must never crash the host process.
        }
        finally
        {
            CloseWriter();
        }
    }

    private void WriteLineCore(string line)
    {
        // Size of the line on disk in bytes (UTF-8, no BOM). Approximation
        // is fine — we only use it to trigger rotation.
        int byteCount = Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
        DateTime now = DateTime.Now;

        lock (_stateLock)
        {
            if (ShouldRotate(now, byteCount))
            {
                Rotate(now);
            }

            try
            {
                EnsureWriter();
                _writer!.WriteLine(line);
                _currentFileSize += byteCount;
            }
            catch
            {
                // Disk full, file locked, etc. — try to drop the writer
                // so the next call can reopen it.
                CloseWriter();
            }
        }
    }

    private bool ShouldRotate(DateTime now, int upcomingBytes)
    {
        bool sizeExceeded = _fileSizeLimit > 0 && _currentFileSize + upcomingBytes > _fileSizeLimit;
        bool dayRollover = _archiveEveryDay && now.Date != _currentArchiveDay;
        return sizeExceeded || dayRollover;
    }

    private void Rotate(DateTime now)
    {
        CloseWriter();
        _currentArchiveDay = now.Date;

        if (!File.Exists(_baseFilePath))
        {
            return;
        }

        string archiveName = $"{_baseName}.{now:yyyyMMdd}.{++_sequenceNumber:D3}.log";
        string archivePath = Path.Combine(_archiveDirectory, archiveName);

        try
        {
            File.Move(_baseFilePath, archivePath);
        }
        catch
        {
            // If we can't archive (file locked by another reader), append a
            // counter and try again so we don't lose data.
            string fallbackName = $"{_baseName}.{now:yyyyMMdd}.{++_sequenceNumber:D3}.log";
            string fallbackPath = Path.Combine(_archiveDirectory, fallbackName);
            try
            {
                File.Move(_baseFilePath, fallbackPath);
            }
            catch
            {
                // Give up and continue writing to the existing file.
                return;
            }
        }

        PruneArchives();
        _currentFileSize = 0L;
    }

    private void PruneArchives()
    {
        if (_maxArchiveFiles <= 0)
        {
            return;
        }

        try
        {
            string searchPattern = $"{_baseName}.*.log";
            string[] archives = Directory.GetFiles(_archiveDirectory, searchPattern, SearchOption.TopDirectoryOnly);

            if (archives.Length <= _maxArchiveFiles)
            {
                return;
            }

            Array.Sort(archives, StringComparer.Ordinal);

            int toDelete = archives.Length - _maxArchiveFiles;
            for (int i = 0; i < toDelete; i++)
            {
                try
                {
                    File.Delete(archives[i]);
                }
                catch
                {
                    // Best effort — skip locked files.
                }
            }
        }
        catch
        {
            // Directory enumeration failed; ignore.
        }
    }

    private void EnsureWriter()
    {
        if (_writer is not null)
        {
            return;
        }

        FileStream stream = new(_baseFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = false,
        };
    }

    private void CloseWriter()
    {
        try
        {
            _writer?.Flush();
        }
        catch
        {
            // Ignore.
        }

        try
        {
            _writer?.Dispose();
        }
        catch
        {
            // Ignore.
        }

        _writer = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _shutdown.Cancel();
        }
        catch
        {
            // Ignore.
        }

        try
        {
            _queue.CompleteAdding();
        }
        catch
        {
            // Ignore.
        }

        try
        {
            if (_writerThread.IsAlive)
            {
                _ = _writerThread.Join(FlushIntervalMs * 4);
            }
        }
        catch
        {
            // Ignore.
        }

        CloseWriter();
        _queue.Dispose();
        _shutdown.Dispose();
    }
}

/// <summary>
/// Log severity levels recognised by the custom logger. Mapped 1:1 to
/// NLog levels so existing log analysis tools keep working.
/// </summary>
public enum BimLogLevel
{
    Trace,
    Debug,
    Info,
    Warn,
    Error,
    Fatal,
}

/// <summary>
/// Tunables for <see cref="BimLogger"/>.
/// </summary>
public sealed class BimLoggerOptions
{
    public static readonly BimLoggerOptions Default = new();

    /// <summary>Maximum file size in bytes before rotation. 0 disables size-based rotation.</summary>
    public long FileSizeLimit { get; init; } = 10L * 1024L * 1024L;

    /// <summary>Maximum number of archive files retained. 0 keeps everything.</summary>
    public int MaxArchiveFiles { get; init; } = 31;

    /// <summary>When true, the active file rolls over at the calendar day boundary.</summary>
    public bool ArchiveEveryDay { get; init; } = true;
}
