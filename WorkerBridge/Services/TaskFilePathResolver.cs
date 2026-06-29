using CommonUtils.FileSystem;
using Microsoft.Win32;
using System.IO;

namespace WorkerBridge.Services;

/// <summary>Определяет путь к файлу задачи из CLI или через диалог выбора файла.</summary>
public static class TaskFilePathResolver
{
    /// <summary>Константа команды.</summary>
    public const string DispatcherLiteral = "WORKER";

    /// <summary>Возвращает true, если Revit запущен orchestrator'ом через CLI.</summary>
    public static bool IsHeadlessLaunch() => HasWorkerCliArgs(Environment.GetCommandLineArgs());

    /// <summary>Пробует определить путь к файлу задачи.</summary>
    public static bool TryResolve(out string? taskFilePath)
    {
        string[] args = Environment.GetCommandLineArgs();

        if (TryResolveCliTaskFile(args, out taskFilePath))
        {
            return true;
        }

        taskFilePath = PromptForTaskFile();
        return !string.IsNullOrEmpty(taskFilePath);
    }

    internal static bool TryResolveCliTaskFile(string[] args, out string? taskFilePath)
    {
        taskFilePath = null;

        if (!HasWorkerCliArgs(args))
        {
            return false;
        }

        string candidate = args[3];
        if (!candidate.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            || !PathValidator.IsValidFilePath(candidate)
            || !File.Exists(candidate))
        {
            return false;
        }

        taskFilePath = candidate;
        return true;
    }

    private static bool HasWorkerCliArgs(string[] args) => args.Length == 4
        && args[1].Equals("/command", StringComparison.OrdinalIgnoreCase)
        && args[2].Equals(DispatcherLiteral, StringComparison.OrdinalIgnoreCase);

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
