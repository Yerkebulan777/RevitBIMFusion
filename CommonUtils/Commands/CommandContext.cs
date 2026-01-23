using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

/// <summary>
/// Represents the context for command execution in Revit.
/// </summary>
public sealed record CommandContext(ExternalCommandData CommandData, ElementSet Elements)
{
    /// <summary>
    /// Provides easy access to the active UI document if it exists.
    /// </summary>
    public UIDocument? UiDocument => CommandData.Application?.ActiveUIDocument;
}
