using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using System.IO;
using System.Text.Json;

namespace ExportModule.Core;

/// <summary>
/// Запрос на экспорт. Immutable — после создания поля не меняются.
/// </summary>
public class ExportRequest
{
    public string RevitFilePath { get; }
    public string RevitFileName { get; }
    public string BaseExportDirectory { get; }
    public bool OpenFolderAfterExport { get; }
    public bool StopOnFirstError { get; }

    /// <summary>
    /// Per-task опции от Worker-оркестратора (TaskFile.options).
    /// <c>null</c> если task-файл не содержит поля <c>options</c>.
    /// Процессоры могут читать конкретные поля, игнорируя неизвестные.
    /// </summary>
    public JsonElement? TaskOptions { get; }

    private ExportRequest(
        string revitFilePath,
        string revitFileName,
        string baseExportDirectory,
        bool openFolderAfterExport,
        bool stopOnFirstError,
        JsonElement? taskOptions)
    {
        RevitFilePath = revitFilePath;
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
        string revitFilePath = PathHelper.GetRevitFilePath(doc);
        string revitFileName = Path.GetFileNameWithoutExtension(revitFilePath);
        string? directoryName = Path.GetDirectoryName(revitFilePath);
        string baseExportDirectory = Path.Combine(directoryName ?? string.Empty, "Export");

        return new ExportRequest(
            revitFilePath,
            revitFileName,
            baseExportDirectory,
            openFolderAfterExport,
            stopOnFirstError,
            taskOptions);
    }

    /// <summary>
    /// Читает boolean-опцию из <see cref="TaskOptions"/> с заданным именем.
    /// Возвращает <paramref name="defaultValue"/> если опция отсутствует или
    /// имеет неподдерживаемый тип.
    /// </summary>
    public bool GetBoolOption(string name, bool defaultValue)
    {
        if (TaskOptions is not { ValueKind: JsonValueKind.Object } options)
        {
            return defaultValue;
        }

        if (!options.TryGetProperty(name, out JsonElement element))
        {
            return defaultValue;
        }

        return element.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => defaultValue,
        };
    }
}
