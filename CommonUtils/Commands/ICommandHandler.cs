#nullable enable
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public interface ICommandHandler
{
    /// <summary>
    /// Gets the unique identifier for this command.
    /// </summary>
    static abstract string CommandName { get; }
    
    /// <summary>
    /// Executes the command using the provided context.
    /// </summary>
    Result Execute(CommandContext context);
}
