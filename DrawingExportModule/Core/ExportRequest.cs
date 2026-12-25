using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using RevitUtils.Helpers;

namespace DrawingExportModule.Core;

public sealed record ExportRequest
{
    public required ExportType ExportType { get; init; }
    public required string SourceRvtPath { get; init; }
    public required string RevitFileName { get; init; }
    public required string BaseDirectory { get; init; }
    public required string? RelativeSubfolder { get; init; }
    public required string SectionName { get; init; }
    public bool IsColorEnabled { get; init; }

    /// <summary>Кнопка ленты: только стандартный PDF24 без номера; worker перебирает все PDF-принтеры.</summary>
    public bool StandardPrinterOnly { get; init; }

    public string ExportDirectory => Directory.CreateDirectory(ExportDirectoryPath).FullName;

    internal const string DwgSearchPattern = "*.dwg";

    public string? OutputFilePath => FileOutputExtension is string extension
        ? Path.Combine(ExportDirectory, RevitFileName + extension)
        : null;

    private string ExportDirectoryPath
    {
        get
        {
            if (!DirectoryLocator.TryGetExportFolderName(ExportType.ToString(), out string folderName))
            {
                throw new InvalidOperationException($"Unsupported export exportType: {ExportType}");
            }

            string exportPath = RelativeSubfolder is string subfolder
                ? Path.Combine(BaseDirectory, folderName, subfolder)
                : Path.Combine(BaseDirectory, folderName);

            return ExportType == ExportType.Dwg
                ? Path.Combine(exportPath, RevitFileName)
                : exportPath;
        }
    }

    internal const string DataFopExtension = ".txt";

    private string? FileOutputExtension => ExportType switch
    {
        ExportType.Pdf => ".pdf",
        ExportType.Nwc => ".nwc",
        ExportType.Ifc => ".ifc",
        ExportType.Data => ".md",
        ExportType.Vrpack => ".fbx",
        _ => null,
    };

    public static ExportRequest FromRevitPath(string revitFilePath, ExportType exportType, string? revitUsername)
    {
        string sourcePath = exportType == ExportType.Nwc
            ? NwcSourcePath.RequireOriginal(revitFilePath)
            : revitFilePath;
        string baseDirectory = DirectoryLocator.GetBaseDirectory(sourcePath, out string sectionName, out string? subfolder);
        string revitFileName = Path.GetFileNameWithoutExtension(sourcePath).TrimUserNameSuffix(revitUsername);

        return new ExportRequest
        {
            IsColorEnabled = sectionName is not "STR",
            RevitFileName = revitFileName,
            SourceRvtPath = exportType == ExportType.Nwc ? LinkFileSearch.ToUncPath(sourcePath) : sourcePath,
            BaseDirectory = baseDirectory,
            RelativeSubfolder = subfolder,
            SectionName = sectionName,
            ExportType = exportType,
        };
    }

    public static ExportRequest FromDocument(Document doc, ExportType exportType)
    {
        string path = exportType == ExportType.Nwc && doc.IsDetached
            ? NwcSourceDocuments.GetOpenedPath(doc)
            : FilePathHelper.GetCentralModelPath(doc);
        return FromRevitPath(path, exportType, doc.Application.Username) with { StandardPrinterOnly = true };
    }
};
