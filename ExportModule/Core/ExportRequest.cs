using CommonUtils.FileSystem;
using RevitUtils.Helpers;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт</summary>
public sealed record ExportRequest
{
    public required ExportType ExportType { get; init; }
    public required string RevitFileName { get; init; }
    public required string BaseDirectory { get; init; }
    public bool StopOnFirstError { get; init; }
    public bool IsColorEnabled { get; init; }

    public string ExportDirectory => GetExportDirectory();


    /// <summary>Собирает запрос из пути к RVT-файлу: путь — единый источник для всех полей.</summary>
    public static ExportRequest FromRevitPath(string revitFilePath, ExportType exportType, bool stopOnFirstError = false)
    {
        return new ExportRequest
        {
            BaseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string _),
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
            IsColorEnabled = DirectoryLocator.IsColorEnabled(revitFilePath),
            StopOnFirstError = stopOnFirstError,
            ExportType = exportType,
        };
    }


    public string GetExportDirectory()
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


};
