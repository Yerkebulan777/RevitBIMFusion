using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public sealed class CommandContext(string commandName, ExternalCommandData commandData, ElementSet elements, IServiceProvider services)
{
    /// <summary>
    /// The identifier of the command being executed.
    /// </summary>
    public string CommandName { get; } = commandName ?? throw new ArgumentNullException(nameof(commandName));

    /// <summary>
    /// Внешние данные, предоставляемые Revit при вызове команды.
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
