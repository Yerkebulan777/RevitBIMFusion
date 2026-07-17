using CommonUtils.FileSystem;
using CommonUtils.Helpers;

namespace CommonUtils.Logging;

/// <summary>Управляет жизненным циклом файлов журнала: стартовый лог, per-task лог, автоочистка.</summary>
public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _basePath = Path.Combine(_documentsPath, "RevitBIMFusion");
    private static AppLogger? _logger;

    /// <summary>Путь к каталогу с per-task логами.</summary>
    public static string LogsDirectory { get; } = Path.Combine(_basePath, "Logs");

    /// <summary>Возвращает текущий AppLogger (стартовый).</summary>
    public static AppLogger ResolveLogger() => _logger ?? LazyInitializer.EnsureInitialized(ref _logger, () => new AppLogger(Path.Combine(_basePath, "RevitBIMFusion.log")))!;


    public static void Initialize(string revitFileName, string commandText, int maxAgeDays = 3)
    {
        string logFolder = Path.Combine(LogsDirectory, commandText.ToUpperInvariant());
        FileCleaner.CleanupFilesByAge(logFolder, maxAgeDays, "*.log");
        string fileName = Path.GetFileNameWithoutExtension(revitFileName);
        string safeName = $"{fileName} {commandText}".GetSafeFileName();
        string logPath = Path.Combine(logFolder, safeName + ".log");

        _ = DirectoryLocator.EnsureCreated(logFolder);
        AppLogger? previous = Interlocked.Exchange(ref _logger, new AppLogger(logPath, overwriteOnInit: true));
        previous?.Dispose();
    }


    public static void Shutdown()
    {
        AppLogger? previous = Interlocked.Exchange(ref _logger, null);
        previous?.Dispose();
    }


}
