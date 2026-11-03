using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Commands;

public sealed class AutoDimensionWorkerCommand(ILogger<AutoDimensionWorkerCommand> logger) : IWorkerCommand
{
    public string CommandText => "AUTODIM";

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
        => new(Path.GetFileNameWithoutExtension(task.FilePath), () => Run(application, task));

    private ResultFile Run(UIApplication application, TaskFile task)
    {
        if (!TaskFilePathResolver.TryResolveEnvTaskFile(out _) || application.Application.Documents.Size != 0)
        {
            return ResultFile.Failed("AUTODIM requires a dedicated Worker Revit process with no open documents.");
        }
        string directory = Path.GetFullPath(task.OutputDirectory);
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            return ResultFile.Failed("AUTODIM outputDirectory must be empty.");
        }
        Directory.CreateDirectory(directory);
        string logPath = LogManager.ResolveLogger().FilePath;
        File.WriteAllText(Path.Combine(directory, "report.md"), "# AUTODIM batch\n\nOpening model; no RVT will be saved.\n");
        try
        {
            using var monitor = new RevitDialogMonitor(application, logger, enabled: true); // Run() already requires the worker env task file.
            using OpenOptions options = RevitFileHelper.CreateAuditDetachOptions();
            using ModelPath model = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
            using UIDocument uidoc = application.OpenAndActivateDocument(model, options, detachAndPrompt: true)
                ?? throw new InvalidOperationException("Could not open model.");
            DimensionResult result = DimensionBatch.Run(uidoc, directory, task.ReplaceForeignDimensions, task.LargestViewOnly);
            return (result.IsComplete ? ResultFile.Done(directory) : ResultFile.Failed(result.Message))
                with { OutputFiles = directory };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "AUTODIM batch failed.");
            File.WriteAllText(Path.Combine(directory, "error.txt"), ex.ToString());
            File.AppendAllText(Path.Combine(directory, "report.md"), "\nBatch failed. See error.txt and opening.log.\n");
            return ResultFile.Failed(ex.Message, ex.ToString()) with { OutputFiles = directory };
        }
        finally
        {
            LogManager.Shutdown();
            if (File.Exists(logPath))
            {
                File.Copy(logPath, Path.Combine(directory, "opening.log"));
            }
        }
    }
}
