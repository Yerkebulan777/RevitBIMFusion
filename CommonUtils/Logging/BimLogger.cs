using System.Globalization;
using System.IO;
using System.Text;

namespace CommonUtils.Logging;

/// <summary>
/// Thread-safe file logger used by <see cref="BimLogManager"/>.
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
/// Per-file overwrite policy: the file name is the only key — the date
/// is informational and is recorded inside the log line, not in the file
/// name. On every host start the active log file is deleted and recreated
/// empty (see <see cref="BimLoggerOptions.OverwriteOnInit"/>), so a fresh
/// run always produces a clean log. Size-based rotation remains enabled
/// (10 MB default) to keep a single run from growing without bound, but
/// rotated files are not date-stamped.
/// </para>
/// <para>
/// Date-stamped archives (<c>{baseName}.{yyyyMMdd}.{seq}.log</c>) are
/// only produced when <see cref="BimLoggerOptions.ArchiveEveryDay"/> is
/// enabled. With it off (the default), day-rollover is tracked internally
/// so the running size counter stays accurate, but the file itself is
/// not renamed or moved.
/// </para>
/// <para>
/// Designed to be safe to call from any thread. Writes are intentionally
/// synchronous and flushed per record so a live Revit session always leaves
/// readable logs on disk.
/// </para>
/// </remarks>
public sealed class BimLogger : IDisposable
{
    private const string DateFormat = "yyyy-MM-dd HH:mm:ss.ffff zzz";
    private const string ExceptionNewlineToken = "\r\n";

    private readonly string _baseFilePath;
    private readonly string _archiveDirectory;
    private readonly string _baseName;
    private readonly long _fileSizeLimit;
    private readonly int _maxArchiveFiles;
    private readonly bool _archiveEveryDay;
    private readonly bool _overwriteOnInit;
    private readonly object _stateLock = new();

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
        _overwriteOnInit = options.OverwriteOnInit;
        _currentArchiveDay = DateTime.Now.Date;

        _ = Directory.CreateDirectory(_archiveDirectory);

        if (_overwriteOnInit && File.Exists(_baseFilePath))
        {
            // Per-file overwrite semantics: every host start begins with an
            // empty log file keyed by name. Date is intentionally NOT used in
            // the file name — re-runs replace the previous file in place.
            try
            {
                File.Delete(_baseFilePath);
            }
            catch
            {
                // If the file is locked by a reader, fall through to append
                // mode. Rotation logic below will still keep the size bounded.
            }
        }

        _currentFileSize = File.Exists(_baseFilePath) ? new FileInfo(_baseFilePath).Length : 0L;
    }

    /// <summary>
    /// Appends a single log line and flushes it to disk. Safe to call concurrently.
    /// </summary>
    public void Write(DateTime timestamp, BimLogLevel level, string logger, string message, Exception? exception)
    {
        if (_disposed)
        {
            return;
        }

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
                File.AppendAllText(_baseFilePath, line + Environment.NewLine, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                _currentFileSize += byteCount;
            }
            catch
            {
                // Disk full, file locked, etc. — best-effort logging only.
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
        _currentArchiveDay = now.Date;

        if (!File.Exists(_baseFilePath))
        {
            return;
        }

        // When ArchiveEveryDay is off the file name is stable across days —
        // entries keep writing to the same per-module log file. On size
        // rollover we truncate the active file in place: this is simple and
        // avoids leaving stale archives behind in Revit add-in folders.
        if (!_archiveEveryDay)
        {
            try
            {
                File.Delete(_baseFilePath);
            }
            catch
            {
                // If a reader locked the file, keep appending; the next write
                // will try again if the size limit is still exceeded.
                return;
            }

            _currentFileSize = 0L;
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

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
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
/// <remarks>
/// <para>
/// The defaults implement a per-file overwrite policy: every host start
/// resets the active log file in place, identified by file name only —
/// the date is part of the log line, not the file name. Date-based
/// archives are therefore disabled by default.
/// </para>
/// <para>
/// Size-based rotation is still on (10 MB) so a single run cannot grow
/// the file without bound, but rotated files use the configured file
/// name unchanged. <see cref="MaxArchiveFiles"/> only applies when
/// <see cref="ArchiveEveryDay"/> is enabled.
/// </para>
/// <para>
/// <see cref="RetentionDays"/> is applied by <see cref="BimLogManager.Configure"/>
/// across the whole log directory: every <c>*.log</c> file whose
/// <c>File.GetCreationTime</c> is older than the window is removed
/// before the new loggers open their files. This bounds the total
/// number of stale log files left behind by previous runs or by any
/// process that bypasses the per-file overwrite policy.
/// </para>
/// </remarks>
public sealed class BimLoggerOptions
{
    public static readonly BimLoggerOptions Default = new();

    /// <summary>Maximum file size in bytes before rotation. 0 disables size-based rotation.</summary>
    public long FileSizeLimit { get; init; } = 10L * 1024L * 1024L;

    /// <summary>Maximum number of archive files retained. 0 keeps everything. Only used when <see cref="ArchiveEveryDay"/> is true.</summary>
    public int MaxArchiveFiles { get; init; } = 31;

    /// <summary>
    /// When true, the active file rolls over at the calendar day boundary
    /// and the previous day is archived to a date-stamped file.
    /// Disabled by default — file name stays stable across days.
    /// </summary>
    public bool ArchiveEveryDay { get; init; } = false;

    /// <summary>
    /// When true (default), the existing log file is deleted on logger
    /// construction so every run starts with an empty log. The file name
    /// is the only key — the date inside the file is informational, not
    /// part of the file name.
    /// </summary>
    public bool OverwriteOnInit { get; init; } = true;

    /// <summary>
    /// Maximum age in days of <c>*.log</c> files in the log directory.
    /// Files whose <c>File.GetCreationTime</c> is older than this
    /// window are deleted by <see cref="BimLogManager.Configure"/> on
    /// every (re)configure. <c>0</c> disables retention — nothing is
    /// ever removed by age. Default is <c>7</c> (one week).
    /// </summary>
    public int RetentionDays { get; init; } = 7;
}
