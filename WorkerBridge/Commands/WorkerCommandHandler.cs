using System.IO;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using WorkerBridge.Core;

namespace WorkerBridge.Commands;

public sealed class WorkerCommandHandler(
    IBimTaskExecutor executor,
    ILogger<WorkerCommandHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        UIDocument uidoc = context.UiDocument;

        string? taskFilePath = ResolveTaskFilePath();
        if (string.IsNullOrEmpty(taskFilePath))
        {
            message = "Cancelled: no task file selected.";
            logger.LogInformation(message);
            return Result.Cancelled;
        }

        TaskFile task;
        ResultFile result;
        try
        {
            task = TaskFileParser.Parse(taskFilePath!);
            logger.LogInformation(
                "Running command {Command} on {File} (commandId={CommandId})",
                task.CommandText, task.FilePath, task.CommandId);

            result = executor.Execute(uidoc, task);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Execution failed for {Path}", taskFilePath);
            message = $"Failed: {ex.Message}";
            return Result.Failed;
        }

        try
        {
            ResultFileWriter.Write(task.ResultFilePath, result);
            logger.LogInformation(
                "Result written to {Path}: status={Status}",
                task.ResultFilePath, result.Status);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Failed to write result file to {Path}", task.ResultFilePath);
            message = $"Result write failed: {ex.Message}";
            return Result.Failed;
        }

        message = result.Status == "done"
            ? $"Done: {result.OutputFiles.Count} outputs."
            : $"Failed: {result.ErrorMessage}";
        return result.Status == "done" ? Result.Succeeded : Result.Failed;
    }

    /// <summary>
    /// Production: первый CLI-аргумент Revit, указывающий на существующий .json.
    /// Manual debug: OpenFileDialog при отсутствии подходящего аргумента.
    /// </summary>
    private static string? ResolveTaskFilePath()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (args.Length > 1)
        {
            for (int i = 1; i < args.Length; i++)
            {
                string part = args[i];
                if (part.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && File.Exists(part))
                    return part;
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
