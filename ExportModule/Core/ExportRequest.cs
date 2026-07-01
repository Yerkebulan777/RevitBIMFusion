using CommonUtils.FileSystem;

namespace ExportModule.Core;

/// <summary>Запрос на экспорт</summary>
public sealed record ExportRequest
{
    public required string RevitFileName { get; init; }
    public required string BaseDirectory { get; init; }
    public bool StopOnFirstError { get; init; }
    public bool IsColorEnabled { get; init; }

    /// <summary>Собирает запрос из пути к RVT-файлу: путь — единый источник для всех полей.</summary>
    public static ExportRequest FromRevitPath(string revitFilePath, bool stopOnFirstError = false)
    {
        return new ExportRequest
        {
            BaseDirectory = DirectoryLocator.GetBaseDirectory(revitFilePath, out string _),
            RevitFileName = Path.GetFileNameWithoutExtension(revitFilePath),
            IsColorEnabled = DirectoryLocator.IsColorEnabled(revitFilePath),
            StopOnFirstError = stopOnFirstError,
        };
    }
}
