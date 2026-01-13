#nullable enable
using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public interface ICommandHandler
{
    /// <summary>
    /// Executes the command using the provided context.
    /// </summary>
    Result Execute(CommandContext context);
}
