using Microsoft.Extensions.Logging;
using System.Diagnostics;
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

    // Deadline, не число попыток: тяжёлый титул может spool'иться несколько секунд, и точная
    // граница по времени читается проще, чем счётчик. 10с потолок / 100мс опрос = ~100 проверок.
    private const int DefaultTimeoutMs = 10_000;
    private const int PollIntervalMs = 100;

    /// <summary>
    /// Выполняет экспорт (через <c>Func&lt;bool&gt;</c>) и проверяет создание файла с bounded retry.
    /// Единый API вместо <c>ExportValidator.Verify</c>.
    /// </summary>
    public static bool Verify(Func<bool> exportAction, string expectedPath, ILogger logger)
    {
        if (!exportAction())
        {
            logger.LogWarning("Export action returned false, expected file: {Path}", PathHelper.SanitizeForLog(expectedPath));
            return false;
        }

        return VerifyFileWithRetry(expectedPath, logger);
    }

    /// <summary>
    /// Выполняет экспорт (через <c>Action</c>, void) и проверяет создание файла с bounded retry.
    /// Единый API вместо <c>ExportValidator.Verify</c>.
    /// </summary>
    public static bool Verify(Action exportAction, string expectedPath, ILogger logger)
    {
        exportAction();
        return VerifyFileWithRetry(expectedPath, logger);
    }

    /// <summary>Ожидает появления файла с bounded retry.</summary>
    public static bool VerifyFileWithRetry(string filePath, ILogger logger)
    {
        if (IsDevicePath(filePath))
        {
            logger.LogWarning("Path points to a device, not a file: {Path}", filePath);
            return false;
        }

        // Deadline через Stopwatch (System.Diagnostics) вместо счётчика попыток. Thread.Sleep и
        // Stopwatch работают в потоке команды Revit API: это обычный managed-поток; запрет Revit — на
        // вызов самого API из другого потока и на возврат в него через async/await, а не на
        // блокирующие примитивы. PDF24 пишет PDF отдельным процессом через спулер, поэтому
        // блокировать этот поток ожиданием — корректно и неизбежно (файл нужен перед merge).
        // FileSystemWatcher.WaitForChanged здесь не подходит: для print-spool он ненадёжен —
        // пропускает события и не подтверждает, что драйвер закрыл файл.
        var sw = Stopwatch.StartNew();

        while (sw.ElapsedMilliseconds < DefaultTimeoutMs)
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

            int remaining = (int)(DefaultTimeoutMs - sw.ElapsedMilliseconds);
            if (remaining <= 0)
            {
                break;
            }

            Thread.Sleep(Math.Min(PollIntervalMs, remaining));
        }

        logger.LogWarning("File not produced within {Timeout}ms: expected {Path}. Recent files in temp dir: {Recent}",
            DefaultTimeoutMs, filePath, ListRecentFiles(filePath));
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
