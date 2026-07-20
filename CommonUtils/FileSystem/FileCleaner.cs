using Microsoft.Extensions.Logging;
using System.Linq;

namespace CommonUtils.FileSystem;

public static class FileCleaner
{
    /// <summary>
    /// Удаляет существующий файл.
    /// <paramref name="failureLevel"/> — уровень лога при сбое удаления; по умолчанию <see cref="LogLevel.Error"/>,
    /// но для best-effort очистки (например, task-файла после успешной записи ResultFile) передаётся
    /// <see cref="LogLevel.Warning"/>, т.к. сбой не влияет на уже выполненную команду.
    /// </summary>
    public static void DeleteExistsFile(string filePath, ILogger? logger = null, LogLevel failureLevel = LogLevel.Error)
    {
        if (File.Exists(filePath))
        {
            try
            {
                File.Delete(filePath);
            }
            catch (Exception ex)
            {
                logger?.Log(failureLevel, ex, "Error deleting file '{Path}'", filePath);
            }
        }
    }

    /// <summary>Удаляет файлы в директории, которые не изменялись дольше указанного числа дней.
    /// <paramref name="searchPattern"/> — опциональный фильтр имён (например "*.log").</summary>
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



}
