using CommonUtils.FileSystem;
using Microsoft.Win32;
using System.IO;

namespace WorkerBridge.Services;

/// <summary>Определяет путь к файлу задачи из environment variable или через диалог выбора файла.</summary>
public static class TaskFilePathResolver
{
    /// <summary>Environment variable, через которую оркестратор передаёт абсолютный путь к TaskFile.
    /// Revit не поддерживает запуск AddIn-команд через CLI-аргументы, поэтому передача идёт через
    /// process environment, читается один раз в <c>Application.OnStartup</c> (см. Docs/BimPluginContract.md).</summary>
    public const string TaskFileEnvVar = "REVITBIMFUSION_TASK_FILE";

    /// <summary>Пробует определить путь к файлу задачи.</summary>
    public static bool TryResolve(out string? taskFilePath, out bool isHeadless)
    {
        if (TryResolveEnvTaskFile(out taskFilePath))
        {
            isHeadless = true;
            return true;
        }

        isHeadless = false;
        taskFilePath = PromptForTaskFile();
        return !string.IsNullOrEmpty(taskFilePath);
    }

    public static bool TryResolveEnvTaskFile(out string? taskFilePath)
    {
        taskFilePath = null;

        string? candidate = Environment.GetEnvironmentVariable(TaskFileEnvVar);
        if (string.IsNullOrWhiteSpace(candidate)
            || !Path.IsPathRooted(candidate)
            || !candidate.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            || !PathValidator.IsValidFilePath(candidate)
            || !File.Exists(candidate))
        {
            return false;
        }

        string fullPath = Path.GetFullPath(candidate);

        if (!fullPath.Equals(candidate, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        taskFilePath = fullPath;
        return true;
    }

    private static string? PromptForTaskFile()
    {
        if (Environment.UserInteractive)
        {
            OpenFileDialog dlg = new()
            {
                Title = "Select Worker Task File",
                Filter = "XML files (*.xml)|*.xml",
                CheckFileExists = true,
                Multiselect = false,
            };

            if (true == dlg.ShowDialog())
            {
                return dlg.FileName;
            }
        }
        return null;
    }
}
