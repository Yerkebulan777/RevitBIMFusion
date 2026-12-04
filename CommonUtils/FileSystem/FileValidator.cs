using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace CommonUtils.FileSystem;

public static class FileValidator
{
    private const int TotalTimeoutMs = 120_000;

    public static bool VerifyFileWithRetry(string filePath, ILogger logger) =>
        VerifyFileWithRetry(filePath, logger, TotalTimeoutMs);

    public static bool VerifyFileWithRetry(string filePath, ILogger logger, int timeoutMs) =>
        WaitForReadyFile(filePath, logger, timeoutMs) is not null;

    public static string? WaitForReadyFile(string filePath, ILogger logger, int timeoutMs, string? alternatePath = null)
    {
        var elapsed = Stopwatch.StartNew();
        while (true)
        {
            if (IsFileReady(filePath, logger))
            {
                return filePath;
            }

            if (alternatePath is not null && IsFileReady(alternatePath, logger))
            {
                return alternatePath;
            }

            long remainingMs = timeoutMs - elapsed.ElapsedMilliseconds;
            if (remainingMs <= 0)
            {
                break;
            }

            int delayMs = GetPollDelayMs(elapsed.ElapsedMilliseconds);
            Thread.Sleep((int)Math.Min(delayMs, remainingMs));
        }

        logger.LogWarning("Recent files in temp dir: {Recent}", ListRecentFiles(filePath));

        return null;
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

    private static int GetPollDelayMs(long elapsedMs) => elapsedMs switch
    {
        < 500 => 50,
        < 2_000 => 100,
        < 7_000 => 250,
        _ => 500,
    };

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
