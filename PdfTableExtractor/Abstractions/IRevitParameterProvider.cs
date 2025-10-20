using Autodesk.Revit.DB;
using PdfTableExtractor.Models;

namespace PdfTableExtractor.Abstractions;

/// <summary>
/// Provides Revit parameter metadata for UI consumption.
/// </summary>
public interface IRevitParameterProvider
{
    IReadOnlyList<RevitParameterInfo> GetTextParameters(Document document);
}
