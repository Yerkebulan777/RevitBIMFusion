using CommonUtils.FileSystem;
using System.IO;

namespace WorkerBridge.Services;

/// <summary>Определяет путь к файлу задачи из environment variable.</summary>
public static class TaskFilePathResolver
{
    /// <summary>Environment variable, через которую оркестратор передаёт абсолютный путь к TaskFile.
    /// Revit не поддерживает запуск AddIn-команд через CLI-аргументы, поэтому передача идёт через
    /// process environment, читается один раз в Application.OnStartup (см. Docs/BimPluginContract.md).</summary>
    public const string TaskFileEnvVar = "REVITBIMFUSION_TASK_FILE";

    public static bool TryResolveEnvTaskFile(out string? taskFilePath)
    {
        taskFilePath = null;

        string? candidate = Environment.GetEnvironmentVariable(TaskFileEnvVar);

        if (!string.IsNullOrWhiteSpace(candidate) && Path.IsPathRooted(candidate) && PathValidator.IsValidFilePath(candidate)
            && candidate.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
        {
            string fullPath = Path.GetFullPath(candidate);

            // Отклоняем относительно выглядящие или неканонические пути даже если IsPathRooted прошёл
            // (напр. "C:\a\..\b.xml" рутирован, но не совпадает с собственным GetFullPath).
            if (string.Equals(fullPath, candidate, StringComparison.Ordinal))
            {
                taskFilePath = fullPath;
                return true;
            }
        }

        return false;
    }
}
