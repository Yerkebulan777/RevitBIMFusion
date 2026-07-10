using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>Управляет жизненным циклом файлов журнала: стартовый лог, per-task лог, автоочистка.</summary>
public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _basePath = Path.Combine(_documentsPath, "RevitBIMFusion");
    private static readonly object _lockObj = new();
    private static AppLogger? _logger;

    /// <summary>Путь к каталогу с per-task логами.</summary>
    public static string LogsDirectory { get; } = Path.Combine(_basePath, "Logs");

    /// <summary>Возвращает текущий AppLogger (стартовый или per-task).</summary>
    public static AppLogger ResolveLogger()
    {
        lock (_lockObj)
        {
            string _startupLog = Path.Combine(_basePath, "RevitBIMFusion.log");
            return _logger ??= new AppLogger(_startupLog);
        }
    }


    public static void Initialize(string revitFileName, string commandText, int maxAgeDays = 7)
    {
        FileCleaner.CleanupFilesByAge(LogsDirectory, maxAgeDays, "*.log");

        string fileName = Path.GetFileNameWithoutExtension(revitFileName);
        string safeName = $"{fileName}_{commandText}".GetSafeFileName();
        string logPath = Path.Combine(LogsDirectory, safeName + ".log");

        DirectoryLocator.EnsureCreated(LogsDirectory);

        lock (_lockObj)
        {
            _logger = new AppLogger(logPath, overwriteOnInit: true);
        }
    }


    public static void Shutdown()
    {
        lock (_lockObj)
        {
            _logger = null;
        }
    }
}
