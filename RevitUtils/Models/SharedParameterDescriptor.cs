using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>
/// Describes a shared parameter to be created and bound in a Revit project.
/// </summary>
/// <param name="Name">Parameter display name.</param>
/// <param name="Guid">Stable GUID for the shared parameter definition.</param>
/// <param name="SpecTypeId">Data type (e.g. SpecTypeId.Volume, SpecTypeId.Area).</param>
/// <param name="GroupTypeId">Parameter group in properties dialog (e.g. GroupTypeId.AnalysisResults).</param>
/// <param name="Category">Target category to bind the parameter to.</param>
/// <param name="IsInstance">True for instance parameter, false for type parameter.</param>
public sealed record SharedParameterDescriptor(
    string Name,
    Guid Guid,
    ForgeTypeId SpecTypeId,
    ForgeTypeId GroupTypeId,
    BuiltInCategory Category,
    bool IsInstance = false);
