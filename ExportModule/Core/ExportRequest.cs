using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using System.Text.Json;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт. Immutable.</summary>
public class ExportRequest
{
    public required string RevitFileName { get; init; }
    public required string BaseExportDirectory { get; init; }
    public required string TempDirectory { get; init; }
    public bool OpenFolderAfterExport { get; init; }
    public bool StopOnFirstError { get; init; }

    /// <summary>
    /// Per-task опции от Worker-оркестратора (TaskFile.options).
    /// </summary>
    public JsonElement? TaskOptions { get; init; }
    public bool IsColorEnabled { get; internal set; }

    public static ExportRequest FromDocument(
        Document doc,
        bool openFolderAfterExport = true,
        bool stopOnFirstError = false,
        JsonElement? taskOptions = null,
        string? tempDirectory = null)
    {
        string revitFilePath = FilePathHelper.GetRevitFilePath(doc);
        string directoryName = Path.GetDirectoryName(revitFilePath);

        return new ExportRequest
        {
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
            BaseExportDirectory = Path.Combine(directoryName, "Export"),
            TempDirectory = tempDirectory ?? Path.GetTempPath(),
            OpenFolderAfterExport = openFolderAfterExport,
            StopOnFirstError = stopOnFirstError,
            TaskOptions = taskOptions,
        };
    }
}
