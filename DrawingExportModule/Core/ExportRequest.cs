using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using RevitUtils.Helpers;

namespace DrawingExportModule.Core;

/// <summary>
/// Запрос на экспорт
/// </summary>
public sealed record ExportRequest
{
    public required ExportType ExportType { get; init; }
    public required string RevitFileName { get; init; }
    public required string BaseDirectory { get; init; }
    public required string? RelativeSubfolder { get; init; }
    public required string SectionName { get; init; }
    public bool IsColorEnabled { get; init; }

    public string ExportDirectory
    {
        get
        {
            if (DirectoryLocator.TryGetExportFolderName(ExportType.ToString(), out string folderName))
            {
                string exportPath = RelativeSubfolder is string subfolder
                    ? Path.Combine(BaseDirectory, folderName, subfolder)
                    : Path.Combine(BaseDirectory, folderName);

                if (ExportType == ExportType.Dwg)
                {
                    exportPath = Path.Combine(exportPath, RevitFileName);
                }

                return DirectoryLocator.EnsureCreated(exportPath);
            }

            throw new InvalidOperationException($"Unsupported export exportType: {ExportType}");
        }
    }

    /// <summary>Путь единственного выходного файла (для форматов, не разбитых по листам). Также создаёт ExportDirectory.</summary>
    public string? OutputFilePath
    {
        get
        {
            string? extension = ExportType switch
            {
                ExportType.Pdf => ".pdf",
                ExportType.Dwg => ".dwg",
                ExportType.Nwc => ".nwc",
                ExportType.Ifc => ".ifc",
                ExportType.Data => ".md",
                _ => null,
            };

            return extension is null ? null : Path.Combine(ExportDirectory, $"{RevitFileName}{extension}");
        }
    }

    /// <summary>База, секция и имя файла — из одного пути RVT (стем без суффикса "_{пользователь}").</summary>
    public static ExportRequest FromRevitPath(string revitFilePath, ExportType exportType, string? revitUsername)
    {
        string baseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string sectionName, out string? subfolder);
        string revitFileName = Path.GetFileNameWithoutExtension(revitFilePath).TrimUserNameSuffix(revitUsername);

        return new ExportRequest
        {
            IsColorEnabled = sectionName is not "STR",
            RevitFileName = revitFileName,
            BaseDirectory = baseDirectory,
            RelativeSubfolder = subfolder,
            SectionName = sectionName,
            ExportType = exportType,
        };
    }

    /// <summary>Путь — центральная модель, иначе PathName; имя — стем того же пути.</summary>
    public static ExportRequest FromDocument(Document doc, ExportType exportType)
    {
        string path = FilePathHelper.GetCentralModelPath(doc);
        return FromRevitPath(path, exportType, doc.Application.Username);
    }

    public bool IsFreshOutputAvailable(string revitFilePath, out string outputPath)
    {
        outputPath = string.Empty;

        if (OutputFilePath is string outputFilePath)
        {
            var sourceFile = new FileInfo(revitFilePath);
            var outputFile = new FileInfo(outputFilePath);

            if (sourceFile.Exists && outputFile.Exists)
            {
                bool isFresh = outputFile.LastWriteTimeUtc > sourceFile.LastWriteTimeUtc;
                if (isFresh && DateTime.UtcNow - outputFile.LastWriteTimeUtc < TimeSpan.FromDays(30))
                {
                    outputPath = outputFile.FullName;
                    return true;
                }
            }
        }

        return false;
    }
};
