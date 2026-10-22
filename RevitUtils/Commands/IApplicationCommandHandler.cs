using Autodesk.Revit.UI;

namespace RevitUtils.Commands;

public interface IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message);
}
