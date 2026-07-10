using Microsoft.Extensions.Logging;
using System.Linq;

namespace CommonUtils.FileSystem;

public static class FileCleaner
{
    /// <summary>Удаляет существующий файл.</summary>
    public static void DeleteExistsFile(string filePath, ILogger? logger = null)
    {
        if (File.Exists(filePath))
        {
            try
            {
                File.Delete(filePath);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "Error deleting fl '{Path}'", filePath);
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
