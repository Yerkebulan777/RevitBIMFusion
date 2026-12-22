using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Logging;
using FamilyAutoValidator.Core;
using FamilyAutoValidator.Revit;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion.Commands;

public sealed class FamilyAutoValidateWorkerCommand(ILogger<FamilyAutoValidateWorkerCommand> logger) : IWorkerCommand
{
    public string CommandText => "FAMVAL";

    public PreparedWorkerCommand Prepare(UIApplication application, TaskFile task)
        => new(Path.GetFileNameWithoutExtension(task.FilePath), () => Run(application, task));

    private ResultFile Run(UIApplication application, TaskFile task)
    {
        if (!TaskFilePathResolver.TryResolveEnvTaskFile(out _) || application.Application.Documents.Size != 0)
        {
            return ResultFile.Failed("FAMVAL requires a dedicated Worker Revit process with no open documents.");
        }
        if (!CredentialStore.TryGet(out _, out _))
        {
            return ResultFile.Failed("Family Manager credentials are not saved. Open the add-in settings once in interactive Revit.");
        }
        FamilyValidationSettings settings = FamilyValidationSettings.Load();
        int packageNumber = task.PackageNumber > 0 ? task.PackageNumber : settings.PackageNumber ?? 0;
        if (packageNumber == 0)
        {
            return ResultFile.Failed("ПЧ is not set: pass options/packageNumber in the task file or save it in the add-in settings.");
        }

        string outputDirectory = string.IsNullOrEmpty(task.OutputDirectory)
            ? Path.GetDirectoryName(task.FilePath) ?? string.Empty
            : Path.GetFullPath(task.OutputDirectory);
        Directory.CreateDirectory(outputDirectory);
        string logPath = LogManager.ResolveLogger().FilePath;
        try
        {
            using var monitor = new RevitDialogMonitor(application, logger, enabled: true); // Run() already requires the worker env task file.
            using OpenOptions options = RevitFileHelper.CreateAuditDetachOptions();
            using ModelPath model = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
            using UIDocument uidoc = application.OpenAndActivateDocument(model, options, detachAndPrompt: true)
                ?? throw new InvalidOperationException("Could not open model.");
            string modelTitle = Path.GetFileNameWithoutExtension(task.FilePath);
            string reportPath = FmReportPaths.ModelReport(task.FilePath, modelTitle, task.OutputDirectory);
            var service = new FamilyValidationService(LoggerFactory.CreateLogger<FamilyValidationService>());
            FmValidationRun run = service.Validate(uidoc.Document, packageNumber, reportPath, modelTitle);
            logger.LogInformation("FAMVAL report: {Report}", reportPath);
            string summary = $"Процент валидации: {run.Summary.Percent}%; ошибок: {run.Summary.TotalErrorCount}";
            return ResultFile.Done(reportPath, run.ProjectWarning is { } warning ? $"{summary}. {warning}" : summary);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "FAMVAL task failed.");
            return ResultFile.Failed(ex.Message, ex.ToString());
        }
        finally
        {
            CopyLog(logPath, Path.Combine(outputDirectory, $"{Path.GetFileNameWithoutExtension(task.FilePath)}_validation.log"));
        }
    }

    // A log copy that fails must not turn a finished check into a failed one.
    private void CopyLog(string logPath, string destination)
    {
        try
        {
            if (File.Exists(logPath))
            {
                File.Copy(logPath, destination, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "FAMVAL log was not copied to {Path}", destination);
        }
    }
}
