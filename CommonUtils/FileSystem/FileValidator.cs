using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

/// <summary>
/// Проверяет, что файл создан на диске (с bounded retry).
/// </summary>
public static class FileValidator
{
    /// <summary>
    /// Выполняет экспорт (через <c>Action</c>, void) и проверяет создание файла с bounded retry.
    /// </summary>
    public static bool Verify(Action exportAction, string expectedPath, ILogger logger)
    {
        exportAction();

        return VerifyFileWithRetry(expectedPath, logger);
    }

    /// <summary>
    /// Ожидает появления файла с bounded retry.
    /// </summary>
    public static bool VerifyFileWithRetry(string filePath, ILogger logger)
    {
        int delayMs = 3000;

        const int minValue = 100;
        const int maxValue = 1000;

        for (int attempt = 1; attempt <= minValue; attempt++)
        {
            try
            {
                if (File.Exists(filePath))
                {
                    using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.None);

                    if (fs.Length > 0)
                    {
                        return true;
                    }
                }
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "File is locked during: {Message}", ex.Message);
            }
            finally
            {
                if (delayMs > maxValue)
                {
                    delayMs -= maxValue;
                }

                if (delayMs < minValue)
                {
                    delayMs += minValue;
                }

                Thread.Sleep(delayMs);
            }
        }

        logger.LogWarning("Recent files in temp dir: {Recent}", ListRecentFiles(filePath));
        return false;
    }

    /// <summary>
    /// Недавние PDF в каталоге ожидаемого файла. Диагностика рассогласования имён:
    /// драйвер виртуального принтера может записать файл не под тем именем (например
    /// выкинуть кириллицу из номера листа), и тогда ждать ожидаемый путь бесполезно —
    /// список реальных файлов сразу вскрывает причину.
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
