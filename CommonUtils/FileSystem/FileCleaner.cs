using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

public static class FileCleaner
{
    public static void DeleteExistsFile(string filePath, ILogger? logger = null, LogLevel failureLevel = LogLevel.Error)
    {
        try
        {
            File.Delete(filePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Log(failureLevel, ex, "Error deleting file '{Path}'", filePath);
        }
    }

    public static void MoveOver(string tempPath, string destination)
    {
        if (File.Exists(destination))
        {
            File.Replace(tempPath, destination, null);
        }
        else
        {
            File.Move(tempPath, destination);
        }
    }

    internal static void CleanupFilesByAge(string directory, int maxAgeDays, string searchPattern = "*")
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

    public static bool TryDeleteDirectory(string directory, ILogger logger)
    {
        const int delayMs = 500;
        const int maxAttempts = 5;

        Thread.Sleep(delayMs);

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Temporary directory cleanup failed: {Directory}", directory);
                Thread.Sleep(delayMs);
            }
        }

        return false;
    }



}
