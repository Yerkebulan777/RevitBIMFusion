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

    /// <summary>Собирает запрос из пути к RVT-файлу: база и секция — из пути; имя файла —
    /// из пути (с удалением суффикса "_{имя пользователя}", если передан) либо из параметра.</summary>
    public static ExportRequest FromRevitPath(string revitFilePath, ExportType exportType, string? revitFileName = null, string? revitUsername = null)
    {
        string baseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string sectionName, out string? relativeSubfolder);
        revitFileName ??= Path.GetFileNameWithoutExtension(revitFilePath).TrimUserNameSuffix(revitUsername);
        bool isColorEnabled = sectionName is not "STR";

        return new ExportRequest
        {
            RevitFileName = revitFileName,
            IsColorEnabled = isColorEnabled,
            BaseDirectory = baseDirectory,
            RelativeSubfolder = relativeSubfolder,
            SectionName = sectionName,
            ExportType = exportType,
        };
    }

    /// <summary>База и имя файла от центральной модели, иначе от PathName.</summary>
    public static ExportRequest FromDocument(Document doc, ExportType exportType)
    {
        string centralModelPath = FilePathHelper.TryGetWorksharingCentralPath(doc);
        string exportFileName = StringHelper.BuildExportFileName(doc.PathName, centralModelPath, doc.Application.Username);

        return FromRevitPath(centralModelPath, exportType, exportFileName);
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
