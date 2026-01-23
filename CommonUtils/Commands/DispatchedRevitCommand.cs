using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;

namespace CommonUtils.Commands;

public abstract class DispatchedRevitCommand : IExternalCommand
{
    protected abstract string CommandId { get; }

    protected abstract IServiceProvider GetServiceProvider();

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        IServiceProvider services = GetServiceProvider();
        CommandDispatcher? dispatcher = services.GetService<CommandDispatcher>();

        if (dispatcher is null)
        {
            message = "Command dispatcher service is not available!";
            return Result.Failed;
        }

        return dispatcher.Execute(CommandId, commandData, ref message, elements);
    }
}
