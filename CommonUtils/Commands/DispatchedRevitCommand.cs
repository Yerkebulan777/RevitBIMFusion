#nullable enable
using System;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;

namespace CommonUtils.Commands;

public abstract class DispatchedRevitCommand : IExternalCommand
{
    public static Func<IServiceProvider>? ServiceProviderFactory { get; set; }

    protected abstract string CommandId { get; }

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        if (ServiceProviderFactory is null)
        {
            message = "ServiceProviderFactory is not initialized.";
            return Result.Failed;
        }

        IServiceProvider services = ServiceProviderFactory();
        ICommandDispatcher? dispatcher = services.GetService<ICommandDispatcher>();

        if (dispatcher is null)
        {
            message = "Command dispatcher service is not available!";
            return Result.Failed;
        }

        return dispatcher.Execute(CommandId, commandData, ref message, elements);
    }
}
