using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using System.IO;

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

    private ExportRequest(
        string revitFilePath,
        string revitFileName,
        string baseExportDirectory,
        bool openFolderAfterExport,
        bool stopOnFirstError)
    {
        RevitFilePath = revitFilePath;
        RevitFileName = revitFileName;
        BaseExportDirectory = baseExportDirectory;
        OpenFolderAfterExport = openFolderAfterExport;
        StopOnFirstError = stopOnFirstError;
    }

    public static ExportRequest FromDocument(
        Document doc,
        bool openFolderAfterExport = true,
        bool stopOnFirstError = false)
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
            stopOnFirstError);
    }
}
