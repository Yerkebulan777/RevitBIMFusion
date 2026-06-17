using Autodesk.Revit.UI;

namespace RevitUtils.Commands;

public interface ICommandHandler
{
    Result Execute(CommandContext context, out string message);
}
