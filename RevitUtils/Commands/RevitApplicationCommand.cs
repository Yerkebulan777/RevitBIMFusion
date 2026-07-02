using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using RevitUtils.Helpers;

namespace RevitUtils.Commands;

/// <summary>Запускает обработчик команды без активного UI-документа.</summary>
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
            return CommandExecutionHelper.HandleCommandFailure<THandler>(ex, ref message);
        }
    }
}
