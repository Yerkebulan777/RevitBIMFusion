using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

/// <summary>
/// Generic base class for Revit external commands that dispatch to a typed handler.
/// </summary>
/// <typeparam name="THandler">The type of command handler to resolve from DI.</typeparam>
public abstract class DispatchedRevitCommand<THandler> : IExternalCommand
    where THandler : class, ICommandHandler
{
    protected abstract IServiceProvider GetServiceProvider();

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        IServiceProvider services = GetServiceProvider();
        using IServiceScope scope = services.CreateScope();

        THandler? handler = scope.ServiceProvider.GetService<THandler>();
        if (handler is null)
        {
            message = $"Handler '{typeof(THandler).Name}' not registered.";
            return Result.Failed;
        }

        ILogger<THandler>? logger = scope.ServiceProvider.GetService<ILogger<THandler>>();
        CommandContext context = new(commandData, elements);

        try
        {
            logger?.LogInformation("Executing command: {Handler}", typeof(THandler).Name);
            CommandResult result = handler.Execute(context);
            message = result.Message;
            return result.Result;
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, "Error executing command: {Handler}", typeof(THandler).Name);
            message = ex.Message;
            return Result.Failed;
        }
    }
}
