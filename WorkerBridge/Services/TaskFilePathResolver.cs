using CommonUtils.FileSystem;
using Microsoft.Win32;
using System.IO;

namespace WorkerBridge.Services;

/// <summary>Разрешает путь к BIM task-файлу (CLI args или OpenFileDialog для отладки).</summary>
public static class TaskFilePathResolver
{
    /// <summary>Возвращает абсолютный путь к task-файлу или null при отмене.</summary>
    public static string? Resolve()
    {
        string[] args = Environment.GetCommandLineArgs();

        // Fast path: well-known CLI layout — args[1]="/command", args[4] is the task file.
        if (args.Length >= 5
            && args[1].Equals("/command", StringComparison.OrdinalIgnoreCase)
            && args[4].EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            && PathHelper.IsValidFilePath(args[4])
            && File.Exists(args[4]))
        {
            return args[4];
        }

        // Fallback: scan all args for the first existing .json (back-compat for
        // older orchestrators that do not place the task file at args[4]).
        if (args.Length > 1)
        {
            foreach (string part in args.Skip(1))
            {
                if (part.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    && PathHelper.IsValidFilePath(part)
                    && File.Exists(part))
                {
                    return part;
                }
            }
        }

        return PromptForTaskFile();
    }

    private static string? PromptForTaskFile()
    {
        // Headless guard: on servers / CI / Telegram-Bot worker, Environment.UserInteractive
        // is false and ShowDialog() would either hang waiting for an invisible window
        // manager or return false. Surface the failure as a clean null so the handler
        // returns Result.Cancelled (no result-file written) instead of timing out.
        if (!Environment.UserInteractive)
        {
            return null;
        }

        // OpenFileDialog (Microsoft.Win32) does not implement IDisposable on either
        // .NET Framework or .NET 8.0-windows. Plain new() is correct.
        OpenFileDialog dlg = new()
        {
            Title = "Select Worker Task File",
            Filter = "Task JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
