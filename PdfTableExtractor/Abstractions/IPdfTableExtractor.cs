using PdfTableExtractor.Models;

namespace PdfTableExtractor.Abstractions;

/// <summary>
/// Извлекает структурированные таблицы из файлов PDF.
/// </summary>
public interface IPdfTableExtractor
{
    IReadOnlyList<TableRegion> Extract(string pdfPath, IProgress<string>? progress = null);
}