using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class BimTaskExecutor(ExportCoordinator exportCoordinator, ILogger<BimTaskExecutor> logger) : IBimTaskExecutor
{
    private static readonly Dictionary<string, ExportType> CommandMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = ExportType.Pdf,
        ["DWG"] = ExportType.Dwg,
        ["NWC"] = ExportType.Nwc,
    };

    public ResultFile Execute(UIApplication application, TaskFile task)
    {
        if (!string.IsNullOrEmpty(task.ContractVersion))
        {
            // Split('.', 2) is the .NET Core 2.0+ overload — unavailable on
            // .NET Framework 4.7 (R19). Use the (string[], StringSplitOptions) form
            // to get the same behaviour cross-target.
            int dotIndex = task.ContractVersion!.IndexOf('.');
            string majorVersion = dotIndex >= 0
                ? task.ContractVersion.Substring(0, dotIndex)
                : task.ContractVersion;
            if (majorVersion != "0")
            {
                logger.LogWarning("Unsupported contract version: {Version}", task.ContractVersion);
                return ResultFile.Failed($"Unsupported contract version: {task.ContractVersion}, supported: 0.x");
            }
        }

        if (!task.FilePath.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Invalid file extension: {Path}", task.FilePath);
            return ResultFile.Failed($"Invalid file: expected .rvt extension, got: {task.FilePath}");
        }

        if (!File.Exists(task.FilePath))
        {
            logger.LogWarning("BIM file not found: {Path}", task.FilePath);
            return ResultFile.Failed($"File not found: {task.FilePath}");
        }

        if (!CommandMap.TryGetValue(task.CommandText, out ExportType exportType))
        {
            logger.LogWarning("Unknown BIM command: {Command}", task.CommandText);
            return ResultFile.Failed(
                $"NotImplemented: {task.CommandText}. See BimPluginContract v0.x \u00a7Commands for supported list.");
        }

        // Parse per-task options (JsonElement → ExportRequest.TaskOptions).
        // Recognized keys (case-insensitive):
        //   - "continueOnError"  : bool — if true, keep going after a sheet fails
        //   - "addBookmarks"     : bool — for PDF: logged as accepted, direct processor wiring is a follow-up
        //   - "openFolder"       : bool — if true, open Explorer after export (default false in headless)
        // Unknown keys are preserved in TaskOptions and ignored — processors
        // can pull them via ExportRequest.GetBoolOption.
        JsonElement? options = task.Options;
        bool stopOnFirstError = !GetContinueOnError(options);
        bool openFolder = GetOpenFolder(options);
        LogPdfOptions(options);

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
        OpenOptions openOptions = CreateWorkerOpenOptions();
        Document? document = null;

        try
        {
            logger.LogInformation(
                "Opening Revit file with Audit={Audit} and DetachFromCentralOption={DetachOption}: {Path}",
                openOptions.Audit, openOptions.DetachFromCentralOption, task.FilePath);

            document = application.Application.OpenDocumentFile(modelPath, openOptions);
            var uidoc = new UIDocument(document);

            return ExecuteExport(uidoc, task, exportType, options, openFolder, stopOnFirstError);
        }
        finally
        {
            if (document is not null && document.IsValidObject)
            {
                document.Close(false);
            }
        }
    }

    private ResultFile ExecuteExport(
        UIDocument uidoc,
        TaskFile task,
        ExportType exportType,
        JsonElement? options,
        bool openFolder,
        bool stopOnFirstError)
    {
        var request = ExportRequest.FromDocument(
            uidoc.Document,
            openFolderAfterExport: openFolder,
            stopOnFirstError: stopOnFirstError,
            taskOptions: options);
        ExportResult result = exportCoordinator.Export(uidoc, exportType, request);

        if (!result.IsSuccess)
        {
            return ResultFile.Failed(result.Message);
        }

        IReadOnlyList<string> outputFiles = string.IsNullOrEmpty(result.OutputPath)
            ? Array.Empty<string>()
            : new[] { result.OutputPath };

        return ResultFile.Done(outputFiles);
    }

    private static OpenOptions CreateWorkerOpenOptions()
    {
        var options = new OpenOptions
        {
            Audit = true,
            DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets,
        };

        options.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));

        return options;
    }

    private static bool GetContinueOnError(JsonElement? options)
    {
        if (options is not { ValueKind: JsonValueKind.Object } obj)
        {
            return false;
        }

        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, "continueOnError", StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => false,
                };
            }
        }

        return false;
    }

    private static bool GetOpenFolder(JsonElement? options)
    {
        if (options is not { ValueKind: JsonValueKind.Object } obj)
        {
            return false;
        }

        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, "openFolder", StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    _ => false,
                };
            }
        }

        return false;
    }

    private void LogPdfOptions(JsonElement? options)
    {
        if (options is not { ValueKind: JsonValueKind.Object } obj)
        {
            return;
        }

        foreach (JsonProperty property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, "addBookmarks", StringComparison.OrdinalIgnoreCase)
                || string.Equals(property.Name, "paperFormat", StringComparison.OrdinalIgnoreCase)
                || string.Equals(property.Name, "orientation", StringComparison.OrdinalIgnoreCase)
                || string.Equals(property.Name, "dpi", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation(
                    "Task option received: {Key}={Value} (direct PDF processor wiring is a follow-up)",
                    property.Name, property.Value);
            }
        }
    }
}
