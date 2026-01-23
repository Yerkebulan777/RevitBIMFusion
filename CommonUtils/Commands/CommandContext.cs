using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

/// <summary>
/// Represents the context for command execution in Revit.
/// </summary>
public sealed record CommandContext
{
    public CommandContext(
        string commandName,
        ExternalCommandData commandData,
        ElementSet elements,
        IServiceProvider serviceProvider,
        ILogger logger)
    {
        ArgumentException.ThrowIfNullOrEmpty(commandName);
        ArgumentNullException.ThrowIfNull(commandData);
        ArgumentNullException.ThrowIfNull(elements);
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(logger);

        CommandName = commandName;
        CommandData = commandData;
        Elements = elements;
        ServiceProvider = serviceProvider;
        Logger = logger;
    }

    /// <summary>
    /// The identifier of the command being executed.
    /// </summary>
    public string CommandName { get; }

    /// <summary>
    /// Внешние данные, предоставляемые Revit при вызове команды.
    /// </summary>
    public ExternalCommandData CommandData { get; }

    /// <summary>
    /// Additional elements provided by Revit for the command execution.
    /// </summary>
    public ElementSet Elements { get; }

    /// <summary>
    /// Service provider scope resolved for the current command execution.
    /// </summary>
    public IServiceProvider ServiceProvider { get; }

    /// <summary>
    /// Logger instance for command execution logging.
    /// </summary>
    public ILogger Logger { get; }

    /// <summary>
    /// Provides easy access to the active UI document if it exists.
    /// </summary>
    public UIDocument? UiDocument => CommandData.Application?.ActiveUIDocument;
}
