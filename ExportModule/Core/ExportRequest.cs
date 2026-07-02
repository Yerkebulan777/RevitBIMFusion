using CommonUtils.FileSystem;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт</summary>
public sealed record ExportRequest
{
    public required ExportType Type { get; init; }
    public required string RevitFileName { get; init; }
    public required string BaseDirectory { get; init; }
    public bool StopOnFirstError { get; init; }
    public bool IsColorEnabled { get; init; }

    public string ExportFolderName => Type switch
    {
        ExportType.Pdf => "03_PDF",
        ExportType.Dwg => "02_DWG",
        ExportType.Nwc => "05_NWC",
        _ => throw new ArgumentOutOfRangeException(nameof(Type), Type, null),
    };

    public string ExportDirectory => Type == ExportType.Dwg
        ? Path.Combine(BaseDirectory, ExportFolderName, RevitFileName)
        : Path.Combine(BaseDirectory, ExportFolderName);

    /// <summary>Собирает запрос из пути к RVT-файлу: путь — единый источник для всех полей.</summary>
    public static ExportRequest FromRevitPath(string revitFilePath, ExportType type, bool stopOnFirstError = false)
    {
        return new ExportRequest
        {
            Type = type,
            BaseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string _),
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
            IsColorEnabled = DirectoryLocator.IsColorEnabled(revitFilePath),
            StopOnFirstError = stopOnFirstError,
        };
    }
}
