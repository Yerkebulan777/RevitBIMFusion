using Autodesk.Revit.DB;

namespace RevitUtils.Models;

/// <summary>Параметр группировки листов на одном уровне папки Project Browser.</summary>
public sealed class FolderOptions
{
    /// <summary>Id параметра, по которому группируются элементы на этом уровне.</summary>
    public ElementId ParameterId { get; set; } = ElementId.InvalidElementId;
}
