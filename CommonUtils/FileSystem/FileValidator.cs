using Microsoft.Extensions.Logging;
using System.IO;

namespace CommonUtils.FileSystem;

/// <summary>Проверяет, что файл создан на диске (с bounded retry).</summary>
public static class FileValidator
{
    private static readonly HashSet<string> _reservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private const int DefaultRetries = 5;
    private const int DefaultDelayMs = 100;

    /// <summary>Ожидает появления файла с bounded retry.</summary>
    public static bool VerifyFileWithRetry(string filePath, ILogger logger)
    {
        if (IsDevicePath(filePath))
        {
            logger.LogWarning("Path points to a device, not a file: {Path}", filePath);
            return false;
        }

        for (int attempt = 1; attempt <= DefaultRetries; attempt++)
        {
            if (File.Exists(filePath))
            {
                try
                {
                    using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
                    if (fs.Length > 0)
                    {
                        return true;
                    }
                }
                catch (IOException)
                {
                    // File still locked by printer driver — retry
                }
                catch (NotSupportedException)
                {
                    logger.LogWarning("Path is not a regular file: {Path}", filePath);
                    return false;
                }
            }

            if (attempt < DefaultRetries)
            {
                Thread.Sleep(DefaultDelayMs);
            }
        }

        logger.LogWarning("File not found after {Retries} retries: {Path}", DefaultRetries, filePath);
        return false;
    }

    private static bool IsDevicePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = path!.Trim();

        if (normalized.StartsWith("\\\\.\\", StringComparison.Ordinal))
        {
            return true;
        }

        string candidate = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (candidate.EndsWith(":", StringComparison.Ordinal))
        {
            candidate = candidate.Substring(0, candidate.Length - 1);
        }

        return _reservedDeviceNames.Contains(candidate);
    }
}
