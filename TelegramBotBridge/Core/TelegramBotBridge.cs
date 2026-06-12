using System.IO;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace TelegramBotBridge.Core;

/// <summary>
/// Mock implementation that simulates realistic export behavior:
/// 30-300 sec random delay, ~20% random failure with fake error messages.
/// </summary>
public sealed class MockTelegramExportExecutor(ILoggerFactory loggerFactory)
{
    private const int MinDelayMs = 30_000;
    private const int MaxDelayMs = 300_000;
    private const double FailureRate = 0.2;
    private static readonly string[] FakeErrorMessages = new[]
    {
        "Simulated timeout while exporting",
        "Mock file access error",
        "Test failure: Revit busy",
        "Simulated permission denied",
    };

    private static readonly Random Rng = new();
    private readonly ILogger<MockTelegramExportExecutor> _logger =
        loggerFactory.CreateLogger<MockTelegramExportExecutor>();

    public ResultFile Execute(TaskFile task, CancellationToken cancellationToken = default)
    {
        if (task is null)
            throw new ArgumentNullException(nameof(task));

        int delayMs = Rng.Next(MinDelayMs, MaxDelayMs + 1);
        _logger.LogInformation(
            "MockTelegramExportExecutor: command={Command}, file={File}, delay={DelayMs}ms",
            task.CommandText, task.FilePath, delayMs);

        cancellationToken.WaitHandle.WaitOne(delayMs);
        cancellationToken.ThrowIfCancellationRequested();

        bool fail = Rng.NextDouble() < FailureRate;
        if (fail)
        {
            string err = FakeErrorMessages[Rng.Next(FakeErrorMessages.Length)];
            _logger.LogInformation("Mock outcome: failed ({Error})", err);
            return ResultFile.Failed(err);
        }
        _logger.LogInformation("Mock outcome: done (outputFiles: [])");
        return ResultFile.Done();
    }
}

/// <summary>
/// Handles a Telegram Bot Bridge invocation:
///   1. Opens a file picker for the user to select a task JSON.
///   2. Parses the task, delegates to MockTelegramExportExecutor, writes the result file.
///   3. Reports outcome via the standard message channel.
/// </summary>
public sealed class TelegramBotCommandHandler(
    MockTelegramExportExecutor executor,
    ILoggerFactory loggerFactory) : ICommandHandler
{
    private readonly ILogger<TelegramBotCommandHandler> _logger =
        loggerFactory.CreateLogger<TelegramBotCommandHandler>();

    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;

        string? taskFilePath = PromptForTaskFile();
        if (string.IsNullOrEmpty(taskFilePath))
        {
            message = "Cancelled: no task file selected.";
            _logger.LogInformation(message);
            return Result.Cancelled;
        }

        ResultFile result;
        try
        {
            TaskFile task = TaskFileParser.Parse(taskFilePath);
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

        try
        {
            string resultPath = ResolveResultPath(taskFilePath, result);
            ResultFileWriter.Write(resultPath, result);
            _logger.LogInformation("Result written to {Path}: status={Status}", resultPath, result.Status);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to write result file");
            message = $"Result write failed: {ex.Message}";
            return Result.Failed;
        }

        message = result.Status == "done"
            ? "Done: 0 outputs."
            : $"Failed: {result.ErrorMessage}";
        return result.Status == "done" ? Result.Succeeded : Result.Failed;
    }

    private static string? PromptForTaskFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Select Telegram Bot Task File",
            Filter = "Task JSON files (*.json)|*.json|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private static string ResolveResultPath(string taskFilePath, ResultFile _)
    {
        string dir = Path.GetDirectoryName(taskFilePath) ?? ".";
        string name = Path.GetFileNameWithoutExtension(taskFilePath);
        return Path.Combine(dir, $"result_{name}.json");
    }
}
