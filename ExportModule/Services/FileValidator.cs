using Microsoft.Extensions.Logging;
using System.IO;

namespace ExportModule.Services;

/// <summary>
/// Проверяет, что файл создан на диске. Принтеры (особенно «Microsoft Print to
/// PDF») пишут в файл асинхронно после возврата из <c>SubmitPrint</c> — между
/// «SubmitPrint вернул true» и реальным появлением файла может пройти 100-500 мс.
/// <para>
/// Источник: референс <c>RevitBIMTool/Utils/Common/FileValidator.cs</c>.
/// </para>
/// </summary>
internal static class FileValidator
{
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Ожидает появления файла с bounded retry.
    /// </summary>
    /// <param name="filePath">Ожидаемый путь к PDF.</param>
    /// <param name="retries">Максимум попыток (по умолчанию 5).</param>
    /// <param name="delayMs">Пауза между попытками, мс (по умолчанию 200).</param>
    /// <returns><c>true</c> если файл появился и его размер &gt; 0.</returns>
    public static bool VerifyFileWithRetry(
        string filePath,
        ILogger? logger = null,
        int retries = 5,
        int delayMs = 200)
    {
        if (IsDevicePath(filePath))
        {
            logger?.LogWarning("Path points to a device, not a file: {Path}", filePath);
            return false;
        }

        for (int attempt = 1; attempt <= retries; attempt++)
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
                    logger?.LogWarning("Path is not a regular file: {Path}", filePath);
                    return false;
                }
            }

            if (attempt < retries)
            {
                Thread.Sleep(delayMs);
            }
        }

        logger?.LogWarning("File not found after {Retries} retries: {Path}", retries, filePath);
        return false;
    }

    private static bool IsDevicePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = path.Trim();

        if (normalized.StartsWith("\\\\.\\", StringComparison.Ordinal))
        {
            return true;
        }

        string candidate = Path.GetFileName(normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (candidate.EndsWith(":", StringComparison.Ordinal))
        {
            candidate = candidate.Substring(0, candidate.Length - 1);
        }

        return ReservedDeviceNames.Contains(candidate);
    }
}
