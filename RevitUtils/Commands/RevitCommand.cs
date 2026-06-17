using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Commands;

public abstract class RevitCommand<THandler> : IExternalCommand
    where THandler : class, ICommandHandler
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            CommandContext context = commandData.CreateContext();
            THandler handler = commandData.ResolveHandler<THandler>();

            return handler.Execute(context, out message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            ILogger? logger = TryGetLogger();
            logger?.LogError(ex, "Command {CommandName} failed", typeof(THandler).Name);
            message = ex.Message;
            return Result.Failed;
        }
    }

    private static ILogger? TryGetLogger()
    {
        try
        {
            return ServiceProviderHost.GetRequiredService<ILogger<RevitCommand<THandler>>>();
        }
        catch
        {
            return null;
        }
    }
}
