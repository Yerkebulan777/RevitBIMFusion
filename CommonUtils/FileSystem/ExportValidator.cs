using Microsoft.Extensions.Logging;
using System.IO;

namespace CommonUtils.FileSystem;

/// <summary>
/// Выполняет экспорт и проверяет, что выходной файл создан.
/// </summary>
/// <remarks>
/// Устарел. Используйте <see cref="FileValidator.Verify(Func{bool}, string, ILogger)"/>
/// или <see cref="FileValidator.Verify(Action, string, ILogger)"/> — они используют
/// bounded retry и централизованы в <see cref="FileValidator"/>.
/// </remarks>
[Obsolete("Use FileValidator.Verify instead — it has bounded retry.")]
public static class ExportValidator
{
    /// <summary>Выполняет экспорт (через Func, возвращающий true/false) и проверяет создание файла.</summary>
    public static bool Verify(Func<bool> exportAction, string expectedPath, ILogger logger)
    {
        if (!exportAction())
        {
            logger.LogWarning("Export action returned false, expected file: {Path}", PathHelper.SanitizeForLog(expectedPath));
            return false;
        }

        return CheckFileExists(expectedPath, logger);
    }

    /// <summary>Выполняет экспорт (через Action, void) и проверяет создание файла.</summary>
    public static bool Verify(Action exportAction, string expectedPath, ILogger logger)
    {
        exportAction();

        return CheckFileExists(expectedPath, logger);
    }

    private static bool CheckFileExists(string expectedPath, ILogger logger)
    {
        if (!File.Exists(expectedPath))
        {
            logger.LogWarning("File not found after export: {Path}", PathHelper.SanitizeForLog(expectedPath));
            return false;
        }

        return true;
    }
}
