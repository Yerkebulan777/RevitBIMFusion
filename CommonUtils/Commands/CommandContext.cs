#nullable enable
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

/// <summary>
/// Represents the context for command execution in Revit.
/// </summary>
public sealed record CommandContext(string CommandName, ExternalCommandData CommandData, ElementSet Elements, IServiceProvider Services, ILogger Logger, string Message = "")
{
    /// <summary>
    /// The identifier of the command being executed.
    /// </summary>
    public string CommandName { get; } = CommandName ?? throw new ArgumentNullException(nameof(CommandName));

    /// <summary>
    /// Внешние данные, предоставляемые Revit при вызове команды.
    /// </summary>
    public ExternalCommandData CommandData { get; } = CommandData ?? throw new ArgumentNullException(nameof(CommandData));

    /// <summary>
    /// Additional elements provided by Revit for the command execution.
    /// </summary>
    public ElementSet Elements { get; } = Elements ?? throw new ArgumentNullException(nameof(Elements));

    /// <summary>
    /// Service provider scope resolved for the current command execution.
    /// </summary>
    public IServiceProvider ServiceProvider { get; } = Services ?? throw new ArgumentNullException(nameof(Services));

    /// <summary>
    /// Logger instance for command execution logging.
    /// </summary>
    public ILogger Logger { get; } = Logger ?? throw new ArgumentNullException(nameof(Logger));

    /// <summary>
    /// Gets or sets the error message that will be returned to Revit when a command fails.
    /// </summary>
    public string Message { get; set; } = Message;

    /// <summary>
    /// Result returned to Revit for the command execution.
    /// </summary>
    public Result Result { get; set; } = Result.Succeeded;

    /// <summary>
    /// Provides easy access to the active UI document if it exists.
    /// </summary>
    public UIDocument? UiDocument => CommandData.Application?.ActiveUIDocument;
}
