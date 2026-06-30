using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using RevitUtils.Helpers;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт</summary>
public sealed record ExportRequest
{
    public required string RevitFileName { get; init; }
    public required string BaseExportDirectory { get; init; }
    public bool StopOnFirstError { get; init; }
    public bool IsColorEnabled { get; init; }

    public static ExportRequest FromDocument(Document doc, bool stopOnFirstError = false)
    {
        string revitFilePath = FilePathHelper.GetRevitFilePath(doc);

        return new ExportRequest
        {
            BaseExportDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string _),
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
            IsColorEnabled = DirectoryLocator.IsColorEnabled(revitFilePath),
            StopOnFirstError = stopOnFirstError,
        };
    }
}
