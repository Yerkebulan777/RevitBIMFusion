using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

/// <summary>
/// Проверяет, что файл создан на диске (с bounded retry).
/// </summary>
public static class FileValidator
{
    /// <summary>
    /// Выполняет экспорт (через Action, void) и проверяет создание файла с bounded retry.
    /// </summary>
    public static bool Verify(Action exportAction, string expectedPath, ILogger logger)
    {
        exportAction();

        return VerifyFileWithRetry(expectedPath, logger);
    }

    /// <summary>
    /// Ожидает появления файла с bounded retry.
    /// </summary>
    /// <summary>
    /// Ожидает появления файла с bounded retry (~4 мин 10 с, 500 попыток × 500 мс).
    /// </summary>
    public static bool VerifyFileWithRetry(string filePath, ILogger logger)
    {
        const int delayMs = 500;
        const int maxAttempts = 500;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (IsFileReady(filePath, logger))
            {
                return true;
            }

            if (attempt < maxAttempts)
            {
                Thread.Sleep(delayMs);
            }
        }

        logger.LogWarning("Recent files in temp dir: {Recent}", ListRecentFiles(filePath));
        return false;
    }

    internal static bool IsFileReady(string filePath, ILogger logger)
    {
        try
        {
            var file = new FileInfo(filePath);
            if (!file.Exists || file.Length == 0)
            {
                return false;
            }

            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
            return stream.Length > 0;
        }
        catch (IOException ex)
        {
            logger.LogDebug(ex, "File is locked during: {Message}", ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Недавние PDF в каталоге ожидаемого файла. Диагностика: если ожидаемого имени нет,
    /// список показывает leftover от предыдущих листов той же сессии (часто это нормально,
    /// а не «принтер переименовал файл»). Ждать дольше при отсутствии целевого имени бессмысленно.
    /// </summary>
    private static string ListRecentFiles(string expectedPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(expectedPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return "temp dir not found";
            }

            string[] recent = [.. Directory.GetFiles(dir, "*.pdf")
                .OrderByDescending(File.GetLastWriteTime).Take(5)
                .Select(path => Path.GetFileName(path) ?? path)];

            return recent.Length > 0 ? string.Join(", ", recent) : "none";
        }
        catch (Exception)
        {
            return "unable to list temp dir";
        }
    }



}
