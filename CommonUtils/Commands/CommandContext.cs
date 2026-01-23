using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

/// <summary>
/// Represents the context for command execution in Revit.
/// </summary>
public sealed record CommandContext(ExternalCommandData CommandData, ElementSet Elements)
{
    /// <summary>
    /// Gets the active UI document. Throws if not available.
    /// </summary>
    public UIDocument UiDocument => CommandData.Application.ActiveUIDocument
        ?? throw new InvalidOperationException("No active UI document.");

    /// <summary>
    /// Gets the active document. Throws if not available.
    /// </summary>
    public Document Document => UiDocument.Document
        ?? throw new InvalidOperationException("No active document.");

    /// <summary>
    /// Gets the active UI document if available, or null.
    /// </summary>
    public UIDocument? UiDocumentOrDefault => CommandData.Application?.ActiveUIDocument;

    /// <summary>
    /// Gets the active document if available, or null.
    /// </summary>
    public Document? DocumentOrDefault => UiDocumentOrDefault?.Document;
}
