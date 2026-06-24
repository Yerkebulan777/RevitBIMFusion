using CommonUtils.FileSystem;
using Microsoft.Win32;
using System.IO;

namespace WorkerBridge.Services;

/// <summary>Разрешает путь к BIM task-файлу (CLI args или OpenFileDialog для отладки).</summary>
public static class TaskFilePathResolver
{
    /// <summary>
    /// Фиксированный литерал, который orchestrator передаёт в argv на позиции 2.
    /// Регистрируется в Revit .addin-манифесте как <c>&lt;CommandName&gt;</c> через
    /// <c>Nice3point.Revit.Toolkit</c> и не меняется между запусками. Реальный тип
    /// команды (PDF / DWG / NWC) лежит в <c>task.json → commandText</c>, а не в argv.
    /// </summary>
    public const string DispatcherLiteral = "WORKER";

    /// <summary>True when Revit was launched by the orchestrator via CLI (args[2] == "WORKER").</summary>
    public static bool IsHeadlessLaunch() => HasWorkerCliArgs(Environment.GetCommandLineArgs());

    /// <summary>Возвращает абсолютный путь к task-файлу или null при отмене.</summary>
    public static string? Resolve()
    {
        // Authoritative contract (Docs/BimPluginContract.md §CLI Arguments):
        //
        //   args[0] = Revit.exe
        //   args[1] = "/command"      — обязательный флаг Revit API
        //   args[2] = "WORKER"        — фиксированный dispatcher, см. DispatcherLiteral
        //   args[3] = <path to task.json>
        //
        // Никаких дополнительных флагов orchestrator не передаёт. Это даёт нам
        // стабильную позиционную схему: если argv содержит лишний слот между
        // dispatcher'ом и task.json, это нарушение контракта со стороны orchestrator'а,
        // и add-in НЕ угадывает — он логирует и возвращает null.
        string[] args = Environment.GetCommandLineArgs();

        if (!HasWorkerCliArgs(args))
        {
            return PromptForTaskFile();
        }

        string candidate = args[3];
        return !candidate.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            || !PathHelper.IsValidFilePath(candidate)
            || !File.Exists(candidate)
            ? PromptForTaskFile()
            : candidate;
    }

    private static bool HasWorkerCliArgs(string[] args) =>
        args.Length >= 4
        && args[1].Equals("/command", StringComparison.OrdinalIgnoreCase)
        && args[2].Equals(DispatcherLiteral, StringComparison.OrdinalIgnoreCase);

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
