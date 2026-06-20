using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using System.Text.Json;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт. Immutable.</summary>
public class ExportRequest
{
    public string RevitFileName { get; }
    public string BaseExportDirectory { get; }
    public string TempDirectory { get; }
    public bool OpenFolderAfterExport { get; }
    public bool StopOnFirstError { get; }

    /// <summary>
    /// Per-task опции от Worker-оркестратора (TaskFile.options).
    /// </summary>
    public JsonElement? TaskOptions { get; }
    public bool IsColorEnabled { get; internal set; }

    private ExportRequest(string revitFileName, string baseExportDirectory, string tempDirectory, bool openFolderAfterExport, bool stopOnFirstError, JsonElement? taskOptions)
    {
        RevitFileName = revitFileName;
        BaseExportDirectory = baseExportDirectory;
        TempDirectory = tempDirectory;
        OpenFolderAfterExport = openFolderAfterExport;
        StopOnFirstError = stopOnFirstError;
        TaskOptions = taskOptions;
    }

    public static ExportRequest FromDocument(Document doc, bool openFolderAfterExport = true, bool stopOnFirstError = false, JsonElement? taskOptions = null, string? tempDirectory = null)
    {
        string revitFilePath = FilePathHelper.GetRevitFilePath(doc);
        string directoryName = Path.GetDirectoryName(revitFilePath);
        string revitFileName = Path.GetFileNameWithoutExtension(revitFilePath);
        string baseExportDirectory = Path.Combine(directoryName, "Export");

        return new ExportRequest(
            revitFileName,
            baseExportDirectory,
            tempDirectory ?? Path.GetTempPath(),
            openFolderAfterExport,
            stopOnFirstError,
            taskOptions);
    }


}
