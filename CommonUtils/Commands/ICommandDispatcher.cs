#nullable enable
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace CommonUtils.Commands
{
    public interface ICommandDispatcher
    {
        Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements);
    }
}