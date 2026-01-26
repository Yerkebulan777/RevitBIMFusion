using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

public interface ICommandHandler
{
    Result Execute(CommandContext context, out string message);
}
