using Autodesk.Revit.DB;
using PdfTableExtractor.Models;

namespace PdfTableExtractor.Abstractions;

/// <summary>
/// Applies values to Revit element parameters based on mark matching.
/// </summary>
public interface IRevitParameterUpdater
{
    /// <summary>
    /// Updates parameter values of elements in the specified document.
    /// </summary>
    /// <param name="document">Revit document containing target elements.</param>
    /// <param name="targetParameter">Parameter definition to write values to.</param>
    /// <param name="markToValue">Mapping of element mark to value to write.</param>
    /// <returns>Result with statistics of the update operation.</returns>
    ApplyDataResult Apply(Document document, Definition targetParameter, IReadOnlyDictionary<string, string> markToValue);
}
