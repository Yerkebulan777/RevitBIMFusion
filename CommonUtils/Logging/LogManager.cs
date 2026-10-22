using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _basePath = Path.Combine(_documentsPath, "RevitBIMFusion");
    public static string LogsDirectory { get; } = Path.Combine(_basePath, "Logs");
    private static AppLogger? _logger;

    public static LogLevel MinimumLevel { get; set; } = LogLevel.Information;

    public static bool IsEnabled(LogLevel level)
        => level != LogLevel.None && level >= MinimumLevel;

    public static AppLogger ResolveLogger() => LazyInitializer.EnsureInitialized(ref _logger, () => new AppLogger(Path.Combine(_basePath, "RevitBIMFusion.log")))!;


    public static void Initialize(string revitFileName, string commandText, int maxAgeDays = 3)
    {
        string logFolder = Path.Combine(LogsDirectory, commandText.ToUpperInvariant());
        FileCleaner.CleanupFilesByAge(logFolder, maxAgeDays, "*.log");
        string fileName = Path.GetFileNameWithoutExtension(revitFileName);
        string safeName = $"{fileName} {commandText}".GetSafeFileName();
        string logPath = Path.Combine(logFolder, safeName + ".log");

        _ = DirectoryLocator.EnsureCreated(logFolder);
        MinimumLevel = LogLevel.Information;
        AppLogger? previous = Interlocked.Exchange(ref _logger, null);
        previous?.Dispose();
        Archive(logPath);
        logPath = ResolveAvailablePath(logPath);
        _ = Interlocked.Exchange(ref _logger, new AppLogger(logPath));
    }


    internal static string ResolveAvailablePath(string logPath)
    {
        if (CanOpenExclusive(logPath))
        {
            return logPath;
        }

        string? directory = Path.GetDirectoryName(logPath);
        if (string.IsNullOrEmpty(directory))
        {
            return logPath;
        }

        string stem = Path.GetFileNameWithoutExtension(logPath);
        for (int suffix = 1; suffix <= 99; suffix++)
        {
            string candidate = Path.Combine(directory, $"{stem} ({suffix}).log");
            if (CanOpenExclusive(candidate))
            {
                return candidate;
            }
        }

        return logPath;
    }


    private static bool CanOpenExclusive(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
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


    public static void Shutdown()
    {
        MinimumLevel = LogLevel.Information;
        AppLogger? previous = Interlocked.Exchange(ref _logger, null);
        previous?.Dispose();
    }


    public static void ShutdownAndDiscardIfClean()
    {
        AppLogger? previous = Interlocked.Exchange(ref _logger, null);
        if (previous is null)
        {
            MinimumLevel = LogLevel.Information;
            return;
        }

        string path = previous.FilePath;
        bool clean = !previous.HadError;

        try
        {
            previous.Dispose();
            string root = Path.GetFullPath(LogsDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (clean
                && Path.GetFullPath(path).StartsWith(
                    root + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                FileCleaner.DeleteExistsFile(path);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
        }

        MinimumLevel = LogLevel.Information;
    }


}
