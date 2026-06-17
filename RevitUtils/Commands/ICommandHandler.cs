using Autodesk.Revit.UI;

namespace RevitUtils.Commands;

public interface ICommandHandler
{
    public Result Execute(CommandContext context, out string message);
}
