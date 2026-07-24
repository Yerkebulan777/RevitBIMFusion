using CommonUtils.FileSystem;

namespace ExportModule.Core;

/// <summary>
/// Запрос на экспорт
/// </summary>
public sealed record ExportRequest
{
    public required ExportType ExportType { get; init; }
    public required string RevitFileName { get; init; }
    public required string BaseDirectory { get; init; }
    public required string SectionName { get; init; }
    public bool IsColorEnabled { get; init; }

    public string ExportDirectory
    {
        get
        {
            if (DirectoryLocator.TryGetExportFolderName(ExportType.ToString(), out string folderName))
            {
                string exportPath = ExportType switch
                {
                    ExportType.Dwg => Path.Combine(BaseDirectory, folderName, RevitFileName),
                    ExportType.Pdf => Path.Combine(BaseDirectory, folderName),
                    ExportType.Nwc => Path.Combine(BaseDirectory, folderName),
                    ExportType.Ifc => Path.Combine(BaseDirectory, folderName),
                    ExportType.Data => Path.Combine(BaseDirectory, folderName),

                    _ => Path.Combine(BaseDirectory, folderName)
                };

                return DirectoryLocator.EnsureCreated(exportPath);
            }

            throw new InvalidOperationException($"Unsupported export exportType: {ExportType}");
        }
    }

    public string? OutputFileExtension => ExportType switch
    {
        ExportType.Pdf => ".pdf",
        ExportType.Dwg => ".dwg",
        ExportType.Nwc => ".nwc",
        ExportType.Ifc => ".ifc",
        ExportType.Data => ".md",
        _ => null,
    };

    /// <summary>Путь единственного выходного файла (для форматов, не разбитых по листам). Также создаёт ExportDirectory.</summary>
    public string? OutputFilePath => OutputFileExtension is null ? null : Path.Combine(ExportDirectory, $"{RevitFileName}{OutputFileExtension}");

    /// <summary>Собирает запрос из пути к RVT-файлу: путь — единый источник для всех полей.</summary>
    public static ExportRequest FromRevitPath(string revitFilePath, ExportType exportType)
    {
        string baseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string sectionName);
        bool isColorEnabled = DirectoryLocator.GetProjectSection(sectionName) is not "KG";
        string revitFileName = Path.GetFileNameWithoutExtension(revitFilePath);

        return new ExportRequest
        {
            RevitFileName = revitFileName,
            IsColorEnabled = isColorEnabled,
            BaseDirectory = baseDirectory,
            SectionName = sectionName,
            ExportType = exportType,
        };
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
