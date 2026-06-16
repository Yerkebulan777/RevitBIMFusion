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
        int retries = 3,
        int delayMs = 200)
    {
        for (int attempt = 1; attempt <= retries; attempt++)
        {
            if (File.Exists(filePath))
            {
                try
                {
                    using FileStream fs = new(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
                    if (fs.Length > 0)
                    { return true; }
                }
                catch (IOException)
                {
                    // File still locked by printer driver — retry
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
}
