using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

/// <summary>
/// Defines a handler that can be resolved and executed through the command dispatcher.
/// </summary>
public interface IRevitCommandHandler
{
    /// <summary>
    /// Executes the command using the provided context.
    /// </summary>
    /// <param name="context">Execution context populated by the dispatcher.</param>
    /// <returns>Result of the command execution.</returns>
    Result Execute(RevitCommandContext context);
}
