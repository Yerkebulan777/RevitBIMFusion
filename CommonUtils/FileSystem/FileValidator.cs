using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

public static class FileValidator
{
    public static bool VerifyFileWithRetry(string filePath, ILogger logger)
    {
        const int delayMs = 500;
        const int maxAttempts = 240;

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (IsFileReady(filePath, logger))
            {
                return true;
            }

            Thread.Sleep(delayMs);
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "File is locked during: {Message}", ex.Message);
            return false;
        }
    }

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
