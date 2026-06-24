using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitUtils.Commands;

/// <summary>Handler for commands that do not require an active UI document (e.g. Worker).</summary>
public interface IApplicationCommandHandler
{
    Result Execute(ExternalCommandData commandData, out string message);
}
