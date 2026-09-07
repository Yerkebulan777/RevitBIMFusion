using CommonUtils.FileSystem;
using CommonUtils.Helpers;

namespace CommonUtils.Logging;

/// <summary>Управляет жизненным циклом файлов журнала: стартовый лог, per-task лог, автоочистка.</summary>
public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _basePath = Path.Combine(_documentsPath, "RevitBIMFusion");
    public static string LogsDirectory { get; } = Path.Combine(_basePath, "Logs");
    private static AppLogger? _logger;


    public static AppLogger ResolveLogger() => LazyInitializer.EnsureInitialized(ref _logger, () => new AppLogger(Path.Combine(_basePath, "RevitBIMFusion.log")))!;


    public static void Initialize(string revitFileName, string commandText, int maxAgeDays = 3)
    {
        string logFolder = Path.Combine(LogsDirectory, commandText.ToUpperInvariant());
        FileCleaner.CleanupFilesByAge(logFolder, maxAgeDays, "*.log");
        string fileName = Path.GetFileNameWithoutExtension(revitFileName);
        string safeName = $"{fileName} {commandText}".GetSafeFileName();
        string logPath = Path.Combine(logFolder, safeName + ".log");

        _ = DirectoryLocator.EnsureCreated(logFolder);
        AppLogger? previous = Interlocked.Exchange(ref _logger, new AppLogger(logPath));
        previous?.Dispose();
    }


    public static void Shutdown()
    {
        AppLogger? previous = Interlocked.Exchange(ref _logger, null);
        previous?.Dispose();
    }


    public static void ShutdownAndDiscardIfClean()
    {
        AppLogger? previous = Interlocked.Exchange(ref _logger, null);
        if (previous is null)
        {
            return;
        }

        string path = previous.FilePath;
        bool clean = !previous.HadWarningOrError;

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
            // Очистка лога не должна мешать записи результата и завершению процесса.
        }
    }


}
