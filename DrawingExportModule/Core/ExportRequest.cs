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

    public string ExportDirectory => DirectoryLocator.EnsureCreated(ExportDirectoryPath);

    internal string DwgCompleteMarkerPath => Path.Combine(ExportDirectoryPath, ".rbf-dwg-export-complete");

    /// <summary>Канонический выходной файл (PDF/NWC/IFC/DATA). Также создаёт ExportDirectory.</summary>
    public string? OutputFilePath
    {
        get
        {
            string[] extensions = FileOutputExtensions;
            return extensions.Length == 0
                ? null
                : Path.Combine(ExportDirectory, $"{RevitFileName}{extensions[0]}");
        }
    }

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

    // WHY: первый элемент — ResultFile; остальные — sidecar, без которых Worker skip запрещён.
    private string[] FileOutputExtensions => ExportType switch
    {
        ExportType.Pdf => [".pdf"],
        ExportType.Nwc => [".nwc"],
        ExportType.Ifc => [".ifc"],
        ExportType.Data => [".md", DataFopExtension],
        _ => [],
    };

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
        TimeSpan maxAge = TimeSpan.FromDays(30);

        // WHY: DWG пишет листы в папку {RevitFileName}/, а не один файл {RevitFileName}.dwg.
        if (ExportType == ExportType.Dwg)
        {
            string directory = ExportDirectoryPath;
            if (!OutputFreshness.IsFresh(revitFilePath, DwgCompleteMarkerPath, maxAge)
                || !OutputFreshness.AreAllFresh(revitFilePath, directory, "*.dwg", maxAge))
            {
                return false;
            }

            outputPath = directory;
            return true;
        }

        string[] extensions = FileOutputExtensions;
        if (extensions.Length == 0)
        {
            return false;
        }

        foreach (string extension in extensions)
        {
            string filePath = Path.Combine(ExportDirectoryPath, $"{RevitFileName}{extension}");
            if (!OutputFreshness.IsFresh(revitFilePath, filePath, maxAge))
            {
                return false;
            }
        }

        outputPath = Path.Combine(ExportDirectoryPath, $"{RevitFileName}{extensions[0]}");
        return true;
    }
};
