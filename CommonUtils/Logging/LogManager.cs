using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

public static class LogManager
{
    private const int MaxLegacyPathLength = 259;
    private const int MaxLogStemLength = 100;
    private const int ReservedSuffixLength = 22;
    private const string LogExtension = ".log";
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _basePath = Path.Combine(_documentsPath, "RevitBIMFusion");
    private static readonly string _fallbackBasePath = Path.Combine(Path.GetTempPath(), "RevitBIMFusion");
    private static readonly string _instanceId = CreateInstanceId();
    private static readonly object _sync = new();
    internal static string LogsDirectory { get; } = Path.Combine(_basePath, "Logs");
    private static AppLogger? _logger;
    private static AppLogger? _startupLogger;

    public static LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    public static bool IsEnabled(LogLevel level)
        => level != LogLevel.None && level >= MinimumLevel;

    private static string CreateInstanceId()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return $"pid-{process.Id}";
    }

    public static AppLogger ResolveLogger()
    {
        AppLogger? logger = Volatile.Read(ref _logger);
        if (logger is not null)
        {
            return logger;
        }

        lock (_sync)
        {
            logger = _logger;
            if (logger is null)
            {
                CleanupLogs(_basePath, 3);
                string startupName = $"RevitBIMFusion {_instanceId}";
                string logRoot = SelectLogRoot(_basePath, string.Empty, _fallbackBasePath, startupName.Length);
                _ = Directory.CreateDirectory(logRoot);
                string path = Path.Combine(logRoot, startupName + LogExtension);
                Archive(path);
                path = ResolveAvailablePath(path, out StreamWriter? writer);
                logger = new AppLogger(path, writer);
                _startupLogger = writer is not null ? logger : null;
                _ = Interlocked.Exchange(ref _logger, logger);
            }
            return logger;
        }
    }


    public static void Initialize(string revitFileName, string commandText, int maxAgeDays = 3)
    {
        string relativeFolder = Path.Combine("Logs", commandText.ToUpperInvariant());
        string logRoot = SelectLogRoot(_basePath, relativeFolder, _fallbackBasePath, 3 + 1 + _instanceId.Length);
        string logFolder = Path.Combine(logRoot, relativeFolder);
        CleanupLogs(_basePath, maxAgeDays);
        string fileName = Path.GetFileNameWithoutExtension(revitFileName);
        // Reserve space for PID, extension and archive or collision suffix within MAX_PATH.
        int maxNameLength = Math.Max(3, Math.Min(
            MaxLogStemLength - 1 - _instanceId.Length,
            MaxLegacyPathLength - logFolder.Length - 1 - 1 - _instanceId.Length - LogExtension.Length - ReservedSuffixLength));
        string safeName = $"{fileName} {commandText}".GetSafeFileName(maxNameLength);
        string logPath = Path.Combine(logFolder, $"{safeName} {_instanceId}.log");

        lock (_sync)
        {
            _ = Directory.CreateDirectory(logFolder);
            MinimumLevel = LogLevel.Information;
            AppLogger? previous = Interlocked.Exchange(ref _logger, null);
            previous?.Dispose();
            Archive(logPath);
            logPath = ResolveAvailablePath(logPath, out StreamWriter? writer);
            _ = Interlocked.Exchange(ref _logger, new AppLogger(logPath, writer));
        }
    }

    internal static string SelectLogRoot(string basePath, string relativeFolder, string fallbackBasePath, int minimumStemLength)
    {
        string folder = Path.Combine(basePath, relativeFolder);
        return folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length + 1
            + minimumStemLength + LogExtension.Length + ReservedSuffixLength <= MaxLegacyPathLength
            ? basePath
            : fallbackBasePath;
    }

    internal static void CleanupLogs(string basePath, int maxAgeDays)
    {
        try
        {
            FileCleaner.CleanupFilesByAge(basePath, maxAgeDays, "RevitBIMFusion.log");
            FileCleaner.CleanupFilesByAge(basePath, maxAgeDays, "RevitBIMFusion *.log");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        try
        {
            string logsDirectory = Path.Combine(basePath, "Logs");
            if (Directory.Exists(logsDirectory))
            {
                foreach (string folder in Directory.GetDirectories(logsDirectory))
                {
                    try
                    {
                        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                        {
                            FileCleaner.CleanupFilesByAge(folder, maxAgeDays, "*.log");
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }


    internal static string ResolveAvailablePath(string logPath, out StreamWriter? writer)
    {
        if (AppLogger.TryOpenWriter(logPath, out writer))
        {
            return logPath;
        }

        string? directory = Path.GetDirectoryName(logPath);
        if (string.IsNullOrEmpty(directory))
        {
            return logPath;
        }

        string stem = Path.GetFileNameWithoutExtension(logPath);
        string candidate = Path.Combine(directory, $"{stem} (1){LogExtension}");
        if (!AppLogger.TryOpenWriter(candidate, out writer))
        {
            candidate = Path.Combine(directory, $"{stem} ({DateTime.UtcNow.Ticks}){LogExtension}");
            _ = AppLogger.TryOpenWriter(candidate, out writer);
        }

        return candidate;
    }

    private static void Archive(string logPath)
    {
        try
        {
            if (File.Exists(logPath))
            {
                string stamp = File.GetLastWriteTime(logPath).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
                File.Move(logPath, Path.Combine(Path.GetDirectoryName(logPath)!, $"{Path.GetFileNameWithoutExtension(logPath)} {stamp}.log"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }


    public static void DiscardCleanStartupLog()
    {
        lock (_sync)
        {
            AppLogger? startupLogger = _startupLogger;
            _startupLogger = null;
            if (startupLogger is not { HadError: false } || !ReferenceEquals(startupLogger, _logger))
            {
                return;
            }

            Shutdown();
            FileCleaner.DeleteExistsFile(startupLogger.FilePath);
        }
    }


    public static void Shutdown()
    {
        lock (_sync)
        {
            MinimumLevel = LogLevel.Information;
            AppLogger? previous = Interlocked.Exchange(ref _logger, null);
            try
            {
                previous?.Dispose();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
            }
        }
    }


}
