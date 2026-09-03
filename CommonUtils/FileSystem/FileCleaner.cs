using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

public static class FileCleaner
{
    /// <summary>
    /// Удаляет существующий файл.
    /// failureLevel — уровень лога при сбое удаления; по умолчанию LogLevel.Error,
    /// но для best-effort очистки (например, task-файла после успешной записи ResultFile) передаётся
    /// LogLevel.Warning, т.к. сбой не влияет на уже выполненную команду.
    /// </summary>
    public static void DeleteExistsFile(string filePath, ILogger? logger = null, LogLevel failureLevel = LogLevel.Error)
    {
        // File.Delete молча пропускает отсутствующий файл (no exception) — guard File.Exists избыточен и даёт TOCTOU.
        try
        {
            File.Delete(filePath);
        }
        catch (Exception ex)
        {
            logger?.Log(failureLevel, ex, "Error deleting file '{Path}'", filePath);
        }
    }

    /// <summary>Удаляет файлы в директории, которые не изменялись дольше указанного числа дней.
    /// searchPattern — опциональный фильтр имён (например "*.log").</summary>
    public static void CleanupFilesByAge(string directory, int maxAgeDays, string searchPattern = "*")
    {
        if (Directory.Exists(directory))
        {
            DateTime cutoff = DateTime.UtcNow.Subtract(TimeSpan.FromDays(maxAgeDays));

            IEnumerable<string> filesToDelete = Directory.GetFiles(directory, searchPattern).Where(fl => File.GetLastWriteTimeUtc(fl) < cutoff);

            foreach (string file in filesToDelete)
            {
                DeleteExistsFile(file);
            }
        }
    }

    /// <summary>Пытается удалить временную директорию без срыва основной операции.</summary>
    public static bool TryDeleteDirectory(string directory, ILogger logger)
    {
        const int delayMs = 1000;
        const int maxAttempts = 3;

        Thread.Sleep(delayMs);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return true;
            }
            catch (DirectoryNotFoundException)
            {
                return true;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(delayMs);
            }
            catch (IOException ex)
            {
                logger.LogWarning(ex, "Temporary directory cleanup failed: {Directory}", directory);
                return false;
            }
        }

        return false;
    }



}
