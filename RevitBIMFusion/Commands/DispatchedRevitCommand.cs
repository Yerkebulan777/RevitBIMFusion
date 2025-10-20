using Autodesk.Revit.UI;
using RevitBIMFusion.Infrastructure;
using RevitBoost.Infrastructure.Commands;

namespace RevitUtils.Commands;

public abstract class DispatchedRevitCommand : IExternalCommand
{
    protected abstract string CommandId { get; }

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        ICommandDispatcher dispatcher = ServiceProviderHost.GetRequiredService<ICommandDispatcher>()
            ?? throw new InvalidOperationException("Command dispatcher service is not available.");

        return dispatcher.Execute(CommandId, commandData, ref message, elements);
    }

}
