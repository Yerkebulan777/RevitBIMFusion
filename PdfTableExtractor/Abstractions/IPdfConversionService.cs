using PdfTableExtractor.Models;

namespace PdfTableExtractor.Abstractions;

/// <summary>
/// Converts PDF documents into Excel workbooks.
/// </summary>
public interface IPdfConversionService
{
    ConversionResult Convert(string pdfPath, IProgress<string>? progress = null);
}

