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
        int retryCount = 0;
        const int maxRetry = 10;
        const int minDelayMs = 100;
        const int maxDelayMs = 1000;
        var random = new Random();

        while (retryCount < maxRetry)
        {
            try
            {
                int randomFactor = random.Next(minDelayMs, maxDelayMs);
                Thread.Sleep(randomFactor);
                if (File.Exists(filePath))
                {
                    using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.None);

                    if (fs.Length > 0)
                    {
                        return true;
                    }
                }
            }
            catch (NotSupportedException ex)
            {
                logger.LogWarning(ex, "Is not a regular file: {Message}", ex.Message);
                return false;
            }
            catch (IOException ex)
            {
                logger.LogDebug(ex, "File is locked during export retry: {FilePath}", filePath);
                continue;
            }
            finally
            {
                retryCount++;
            }
        }

        logger.LogWarning("Recent files in temp dir: {Recent}", ListRecentFiles(filePath));
        return false;
    }

    /// <summary>Недавние PDF в каталоге ожидаемого файла. Диагностика рассогласования имён:
    /// драйвер виртуального принтера может записать файл не под тем именем (например
    /// выкинуть кириллицу из номера листа), и тогда ждать ожидаемый путь бесполезно —
    /// список реальных файлов сразу вскрывает причину.</summary>
    private static string ListRecentFiles(string expectedPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(expectedPath);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return "temp dir not found";
            }

            string[] recent = Directory.GetFiles(dir, "*.pdf")
                .OrderByDescending(File.GetLastWriteTime)
                .Take(5)
                .Select(path => Path.GetFileName(path) ?? path)
                .ToArray();

            return recent.Length > 0 ? string.Join(", ", recent) : "none";
        }
        catch (Exception)
        {
            return "unable to list temp dir";
        }
    }



}
