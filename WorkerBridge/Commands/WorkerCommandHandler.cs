using System.IO;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WorkerBridge.Core;

namespace WorkerBridge.Commands;

/// <summary>
/// Обработчик команды Worker-моста.
/// </summary>
/// <remarks>
/// <para>
/// Реализует BIM-Worker контракт <c>TaskFile</c>/<c>ResultFile</c>
/// (см. <c>TelegramBot/Docs/BimPluginContract.md</c>).
/// </para>
/// <para>
/// Алгоритм:
/// </para>
/// <list type="number">
///   <item>Получает путь к task-файлу — из CLI-аргументов Revit (production)
///         или через диалог выбора файла (manual debug при пустых аргументах).</item>
///   <item>Парсит <see cref="TaskFile"/> через <see cref="TaskFileParser"/>.</item>
///   <item>Делегирует исполнителю (<see cref="MockBimTaskExecutor"/> по умолчанию).</item>
///   <item>Атомарно пишет <see cref="ResultFile"/> в <see cref="TaskFile.ResultFilePath"/>
///         через <see cref="ResultFileWriter"/>. Исполнитель НЕ должен выводить собственный
///         путь — Worker читает результат строго по пути из task-файла.</item>
/// </list>
/// </remarks>
public sealed class WorkerCommandHandler(
    MockBimTaskExecutor executor,
    ILoggerFactory loggerFactory) : ICommandHandler
{
    private readonly ILogger<WorkerCommandHandler> _logger =
        loggerFactory.CreateLogger<WorkerCommandHandler>();

    public Result Execute(CommandContext context, out string message)
    {
        _ = context; // контекст сейчас не используется — путь к task-файлу берём из CLI/диалога
        message = string.Empty;

        string? taskFilePath = ResolveTaskFilePath();
        if (string.IsNullOrEmpty(taskFilePath))
        {
            message = "Cancelled: no task file selected.";
            _logger.LogInformation(message);
            return Result.Cancelled;
        }

        TaskFile task;
        ResultFile result;
        try
        {
            task = TaskFileParser.Parse(taskFilePath!);
            _logger.LogInformation(
                "Running command {Command} on {File} (commandId={CommandId})",
                task.CommandText, task.FilePath, task.CommandId);

            result = executor.Execute(task);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Execution failed for {Path}", taskFilePath);
            message = $"Failed: {ex.Message}";
            return Result.Failed;
        }

        // Контракт: исполнитель обязан писать result в task.ResultFilePath, который
        // задал Worker. Никаких производных путей.
        try
        {
            ResultFileWriter.Write(task.ResultFilePath, result);
            _logger.LogInformation(
                "Result written to {Path}: status={Status}",
                task.ResultFilePath, result.Status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write result file to {Path}", task.ResultFilePath);
            message = $"Result write failed: {ex.Message}";
            return Result.Failed;
        }

        message = result.Status == "done"
            ? $"Done: {result.OutputFiles.Count} outputs."
            : $"Failed: {result.ErrorMessage}";
        return result.Status == "done" ? Result.Succeeded : Result.Failed;
    }

    /// <summary>
    /// Возвращает путь к task-файлу. Production: первый CLI-аргумент Revit, который
    /// указывает на существующий <c>.json</c> (контракт:
    /// <c>Revit.exe /command {CommandText} {FilePath} {TaskFilePath}</c>).
    /// Manual debug: при отсутствии подходящего аргумента (пользователь нажал кнопку
    /// риббона) — диалог выбора файла.
    /// </summary>
    /// <remarks>
    /// Revit API в актуальных версиях не отдаёт сырую командную строку через
    /// <c>Application.Arguments</c>; используем <see cref="Environment.GetCommandLineArgs"/>,
    /// которая работает одинаково на .NET Framework 4.8 и .NET 8.0. Первым элементом
    /// идёт путь к <c>Revit.exe</c> — пропускаем его.
    /// </remarks>
    private static string? ResolveTaskFilePath()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            for (int i = 1; i < args.Length; i++)
            {
                string part = args[i];
                if (part.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(part))
                {
                    return part;
                }
            }
        }
        return PromptForTaskFile();
    }

    private static string? PromptForTaskFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Worker Task File",
            Filter = "Task JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
