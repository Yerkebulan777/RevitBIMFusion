using Autodesk.Revit.DB;
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using RevitUtils.Helpers;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Core;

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
                    _ => Path.Combine(BaseDirectory, folderName),
                };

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
        string baseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string sectionName);
        revitFileName ??= Path.GetFileNameWithoutExtension(revitFilePath).TrimUserNameSuffix(revitUsername);
        bool isColorEnabled = sectionName is not "STR";

        return new ExportRequest
        {
            RevitFileName = revitFileName,
            IsColorEnabled = isColorEnabled,
            BaseDirectory = baseDirectory,
            SectionName = sectionName,
            ExportType = exportType,
        };
    }

    /// <summary>Собирает запрос из открытого документа: имя файла, база и секция — от пути к центральной
    /// модели (общая модель); путь недоступен (не общая модель, сервер вне сети) — от локального файла.</summary>
    public static ExportRequest FromDocument(Document doc, ExportType exportType)
    {
        string? centralModelPath = TryGetCentralModelPath(doc);

        return FromRevitPath(
            centralModelPath ?? doc.PathName,
            exportType,
            StringHelper.BuildExportFileName(doc.PathName, centralModelPath, doc.Application.Username));
    }

    private static string? TryGetCentralModelPath(Document doc)
    {
        try
        {
            return FilePathHelper.GetRevitFilePath(doc);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // Путь центральной модели недоступен (не общая модель, сервер вне сети) — база из локального пути.
            return null;
        }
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
