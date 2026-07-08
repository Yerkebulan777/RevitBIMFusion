using Microsoft.Extensions.Logging;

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
                logger?.LogError(ex, "Error deleting file '{Path}'", filePath);
            }
        }
    }

    /// <summary>Удаляет файлы в директории, которые не изменялись дольше указанного числа дней.
    /// <paramref name="searchPattern"/> — опциональный фильтр имён (например "*.log").</summary>
    public static void CleanupFilesByAge(string directory, int maxAgeDays, ILogger? logger = null, string searchPattern = "*")
    {
        if (Directory.Exists(directory))
        {
            DateTime cutoff = DateTime.UtcNow.AddDays(-maxAgeDays);

            foreach (string file in Directory.GetFiles(directory, searchPattern))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                    {
                        File.Delete(file);
                    }
                }
                catch (Exception ex)
                {
                    logger?.LogWarning(ex, "Failed to delete old file: {Path}", file);
                }
            }
        }
    }

}
