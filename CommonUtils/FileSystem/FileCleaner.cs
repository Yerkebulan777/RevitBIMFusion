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

    /// <summary>Очищает временные файлы. Пропускает null/пустые пути, не бросает исключения при неудаче.</summary>
    public static void CleanupFiles(IEnumerable<string?> paths, ILogger? logger = null)
    {
        foreach (string? path in paths.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Failed to delete temp file: {Path}", path);
            }
        }
    }



}
