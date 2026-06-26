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

    // Тяжёлые листы (титул с растрами) могут.spool'иться >500мс; 5×100 было слишком тесно.
    // 10×200 = потолок 2с на один проблемный лист (успешные возвращаются сразу на первой проверке).
    private const int DefaultRetries = 10;
    private const int DefaultDelayMs = 200;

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

        logger.LogWarning("File not produced after {Retries} retries: expected {Path}. Recent files in temp dir: {Recent}",
            DefaultRetries, filePath, ListRecentFiles(filePath));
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
                .Select(Path.GetFileName)
                .ToArray();

            return recent.Length > 0 ? string.Join(", ", recent) : "none";
        }
        catch (Exception)
        {
            return "unable to list temp dir";
        }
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
