using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Logging;

/// <summary>Управляет жизненным циклом файлов журнала: стартовый лог, per-task лог, автоочистка.</summary>
public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _basePath = Path.Combine(_documentsPath, "RevitBIMFusion");
    private static readonly string _startupLogPath = Path.Combine(_basePath, "RevitBIMFusion.log");
    private static readonly object _lockObj = new();
    private static AppLogger? _logger;

    /// <summary>Путь к каталогу с per-task логами.</summary>
    public static string LogsDirectory { get; } = Path.Combine(_basePath, "Logs");

    /// <summary>Возвращает текущий AppLogger (стартовый или per-task).</summary>
    public static AppLogger ResolveLogger()
    {
        lock (_lockObj)
        {
            return _logger ??= new AppLogger(_startupLogPath);
        }
    }

    /// <summary>Переключает журналирование на per-task файл в каталоге Logs.
    /// Имя: &lt;RevitFileName&gt;_&lt;CommandText&gt;_&lt;commandId&gt;.log. Если файл существует — перезаписывается.
    /// commandId добавляется для сквозной трассировки TaskFile ↔ ResultFile ↔ лог.
    /// Все существующие ILogger&lt;T&gt; автоматически перенаправляются, т.к. BimMelLogger
    /// резолвит AppLogger через делегат на каждый Log() вызов.</summary>
    public static void InitializeForTask(string revitFileName, string commandText, int commandId)
    {
        string safeName = ($"{Path.GetFileNameWithoutExtension(revitFileName)}_{commandText}_{commandId}").GetSafeFileName(asciiOnly: true, fallback: "Sheet");
        string logPath = Path.Combine(LogsDirectory, safeName + ".log");

        _ = Directory.CreateDirectory(LogsDirectory);

        lock (_lockObj)
        {
            _logger = new AppLogger(logPath, overwriteOnInit: true);
        }
    }

    /// <summary>Удаляет .log-файлы старше указанного числа дней (по умолчанию 7).
    /// Вызывается на старте каждой команды. Сбои удаления логируются как warning через <paramref name="logger"/>.
    /// Не прерывает выполнение при ошибках.</summary>
    public static void CleanupOldLogs(int maxAgeDays = 7, ILogger? logger = null) => FileCleaner.CleanupFilesByAge(LogsDirectory, maxAgeDays, logger, "*.log");

    /// <summary>Сбрасывает логгер. Вызывается при завершении работы.</summary>
    public static void Shutdown()
    {
        lock (_lockObj)
        {
            _logger = null;
        }
    }
}
