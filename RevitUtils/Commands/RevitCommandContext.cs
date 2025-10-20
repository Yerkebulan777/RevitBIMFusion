using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

/// <summary>
/// Provides execution context for Revit command handlers resolved through the dispatcher.
/// </summary>
public sealed class RevitCommandContext(string commandId, ExternalCommandData commandData, ElementSet elements, IServiceProvider services)
{

    /// <summary>
    /// The identifier of the command being executed.
    /// </summary>
    public string CommandId { get; } = commandId ?? throw new ArgumentNullException(nameof(commandId));

    /// <summary>
    /// External data provided by Revit when the command is invoked.
    /// </summary>
    public ExternalCommandData CommandData { get; } = commandData ?? throw new ArgumentNullException(nameof(commandData));

    /// <summary>
    /// Additional elements provided by Revit for the command execution.
    /// </summary>
    public ElementSet Elements { get; } = elements ?? throw new ArgumentNullException(nameof(elements));

    /// <summary>
    /// Service provider scope resolved for the current command execution.
    /// </summary>
    public IServiceProvider Services { get; } = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>
    /// Gets or sets the error message that will be returned to Revit when a command fails.
    /// </summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// Provides easy access to the active UI document if it exists.
    /// </summary>
    public UIDocument? UiDocument => CommandData.Application?.ActiveUIDocument;
}
