using Autodesk.Revit.UI;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Text.Json;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class BimTaskExecutor(ExportCoordinator exportCoordinator, ILogger<BimTaskExecutor> logger) : IBimTaskExecutor
{
    private static readonly Dictionary<string, ExportType> _commandMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PDF"] = ExportType.Pdf,
        ["DWG"] = ExportType.Dwg,
        ["NWC"] = ExportType.Nwc,
    };

    public ResultFile Execute(UIApplication application, TaskFile task)
    {
        if (File.Exists(task.FilePath))
        {
            UIDocument? uidoc = null;

            JsonElement? options = task.Options;

            var fileInfo = new FileInfo(task.FilePath);

            if (fileInfo.Extension.Equals(".rvt", StringComparison.OrdinalIgnoreCase))
            {
                if (_commandMap.TryGetValue(task.CommandText, out ExportType exportType))
                {
                    bool openFolder = GetBoolOption(options, "openFolder");

                    bool stopOnFirstError = !GetBoolOption(options, "continueOnError");

                    ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);

                    OpenOptions openOptions = CreateWorkerOpenOptions();

                    try
                    {
                        logger.LogInformation("Opening Revit file with : {Path}", task.FilePath);

                        uidoc = application.OpenAndActivateDocument(modelPath, openOptions, true);

                        return ExecuteExport(uidoc, exportType, options, openFolder, stopOnFirstError);
                    }
                    finally
                    {
                        if (uidoc is not null && uidoc.IsValidObject && uidoc.Document.Close(false))
                        {
                            // Log that the document was closed successfully
                        }
                    }
                }

                logger.LogWarning("Unknown BIM command: {Command}", task.CommandText);
                return ResultFile.Failed($"NotImplemented: {task.CommandText}.");
            }

            logger.LogWarning("Invalid file extension: {Path}", task.FilePath);
            return ResultFile.Failed($"Invalid file: expected .rvt extension, got: {fileInfo.Extension}");

        }

        logger.LogWarning("BIM file not found: {Path}", task.FilePath);
        return ResultFile.Failed($"File not found: {task.FilePath}");
    }

    private ResultFile ExecuteExport(UIDocument uidoc, ExportType exportType, JsonElement? options, bool openFolder, bool stopOnFirstError)
    {
        var request = ExportRequest.FromDocument(uidoc.Document, openFolder, stopOnFirstError, options);

        ExportResult result = exportCoordinator.Export(uidoc, exportType, request);

        return !result.IsSuccess ? ResultFile.Failed(result.Message) : ResultFile.Done(result.OutputPath);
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

    private static bool GetBoolOption(JsonElement? options, string name)
    {
        if (options is { ValueKind: JsonValueKind.Object } obj)
        {
            // Найдите свойство с указанным именем и верните его логическое значение, если оно найдено.
            return obj.EnumerateObject()
                .Where(property => string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                .Select(property => property.Value.ValueKind == JsonValueKind.True).FirstOrDefault();
        }

        return false;
    }
}
