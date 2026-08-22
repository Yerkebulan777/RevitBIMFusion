namespace DrawingExportModule.Core;

/// <summary>Результат экспорта: успех означает полное выполнение.</summary>
public sealed record ExportResult(bool IsSuccess, string Message, string OutputPath)
{
    public static ExportResult Success(string outputPath) => new(true, string.Empty, outputPath);

    public static ExportResult Failure(string message) => new(false, message, string.Empty);
}
