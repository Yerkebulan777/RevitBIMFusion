using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт. Immutable record.</summary>
public sealed record ExportRequest
{
    public required string RevitFileName { get; init; }
    public required string BaseExportDirectory { get; init; }
    public required string TempDirectory { get; init; }
    public bool OpenFolderAfterExport { get; init; }
    public bool StopOnFirstError { get; init; }
    public bool IsColorEnabled { get; init; }

    public static ExportRequest FromDocument(Document doc, bool openFolderAfterExport = true, bool stopOnFirstError = false)
    {
        string revitFilePath = FilePathHelper.GetRevitFilePath(doc);
        string directoryName = Path.GetDirectoryName(revitFilePath)
            ?? throw new InvalidOperationException("Could not determine document directory.");

        return new ExportRequest
        {
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
            BaseExportDirectory = Path.Combine(directoryName, "Export"),
            OpenFolderAfterExport = openFolderAfterExport,
            StopOnFirstError = stopOnFirstError,
            TempDirectory = Path.GetTempPath(),
        };
    }
}
