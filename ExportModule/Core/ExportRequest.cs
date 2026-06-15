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
    public bool OpenFolderAfterExport { get; } = true;
    public bool UseColorForPdf { get; } = true;

    private ExportRequest(string revitFilePath, string revitFileName, string baseExportDirectory)
    {
        RevitFilePath = revitFilePath;
        RevitFileName = revitFileName;
        BaseExportDirectory = baseExportDirectory;
    }

    public static ExportRequest FromDocument(Document doc)
    {
        string revitFilePath = PathHelper.GetRevitFilePath(doc);
        string revitFileName = Path.GetFileNameWithoutExtension(revitFilePath);
        string baseExportDirectory = Path.Combine(Path.GetDirectoryName(revitFilePath)!, "Export");

        return new ExportRequest(revitFilePath, revitFileName, baseExportDirectory);
    }
}