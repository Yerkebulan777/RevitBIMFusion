using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using CommonUtils.Logging;

namespace RevitUtils.Commands;

/// <summary>
/// Base for commands that do not require an active UI document.
/// Resolves the handler and invokes it directly without building a CommandContext.
/// </summary>
public abstract class RevitApplicationCommand<THandler> : IExternalCommand
    where THandler : class, IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        using (ToolkitResolveScope.Enter(GetType()))
        {
            return ExecuteCore(commandData, ref message);
        }
    }

    private static Result ExecuteCore(ExternalCommandData commandData, ref string message)
    {
        try
        {
            THandler handler = HandlerRegistry.Resolve<THandler>();
            return handler.Execute(commandData, out message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            IBimLegacyLogger? logger = TryGetLogger();
            logger?.Error(ex, "Command {0} failed", typeof(THandler).Name);
            message = ex.Message;
            return Result.Failed;
        }
    }

    private static IBimLegacyLogger? TryGetLogger()
    {
        try
        {
            return BimLogManager.GetLogger(typeof(THandler).FullName ?? typeof(THandler).Name);
        }
        catch
        {
            return null;
        }
    }
}
