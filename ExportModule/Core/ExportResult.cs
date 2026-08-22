namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Core;

/// <summary>Результат экспорта: успех означает полное выполнение.</summary>
public sealed record ExportResult(bool IsSuccess, string Message, string OutputPath)
{
    public static ExportResult Success(string outputPath) => new(true, string.Empty, outputPath);

    public static ExportResult Failure(string message) => new(false, message, string.Empty);
}
