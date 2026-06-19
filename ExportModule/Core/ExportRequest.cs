using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using System.IO;
using System.Text.Json;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт. Immutable.</summary>
public class ExportRequest
{
    public string RevitFileName { get; }
    public string BaseExportDirectory { get; }
    public bool OpenFolderAfterExport { get; }
    public bool StopOnFirstError { get; }

    /// <summary>Per-task опции от Worker-оркестратора (TaskFile.options).</summary>
    public JsonElement? TaskOptions { get; }

    private ExportRequest(
        string revitFileName,
        string baseExportDirectory,
        bool openFolderAfterExport,
        bool stopOnFirstError,
        JsonElement? taskOptions)
    {
        RevitFileName = revitFileName;
        BaseExportDirectory = baseExportDirectory;
        OpenFolderAfterExport = openFolderAfterExport;
        StopOnFirstError = stopOnFirstError;
        TaskOptions = taskOptions;
    }

    public static ExportRequest FromDocument(
        Document doc,
        bool openFolderAfterExport = true,
        bool stopOnFirstError = false,
        JsonElement? taskOptions = null)
    {
        string revitFilePath = FilePathHelper.GetRevitFilePath(doc);
        string revitFileName = Path.GetFileNameWithoutExtension(revitFilePath);
        string? directoryName = Path.GetDirectoryName(revitFilePath);
        string baseExportDirectory = Path.Combine(directoryName ?? string.Empty, "Export");

        return new ExportRequest(
            revitFileName,
            baseExportDirectory,
            openFolderAfterExport,
            stopOnFirstError,
            taskOptions);
    }

    /// <summary>Читает boolean-опцию из TaskOptions. Возвращает defaultValue при отсутствии или неверном типе.</summary>
    public bool GetBoolOption(string name, bool defaultValue)
    {
        return TaskOptions is not { ValueKind: JsonValueKind.Object } options
            ? defaultValue
            : !options.TryGetProperty(name, out JsonElement element)
            ? defaultValue
            : element.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => defaultValue,
            };
    }
}
