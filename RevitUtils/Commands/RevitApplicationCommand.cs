using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.Helpers;
using RevitUtils.Helpers;

namespace RevitUtils.Commands;

public abstract class RevitApplicationCommand<THandler>(Func<THandler> createHandler) : IExternalCommand
    where THandler : class, IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
#if REVIT2019
        AppDomain.CurrentDomain.AssemblyResolve += ResolveHelper.ResolveAssembly;
        try
        {
            return ExecuteCore(commandData, ref message);
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= ResolveHelper.ResolveAssembly;
        }
#else
        using (ResolveHelper.BeginAssemblyResolveScope(GetType()))
        {
            return ExecuteCore(commandData, ref message);
        }
#endif
    }

    private Result ExecuteCore(ExternalCommandData commandData, ref string message)
    {
        try
        {
            THandler handler = createHandler();
            return handler.Execute(commandData, out message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            return CommandExecutionHelper.HandleCommandFailure<THandler>(ex, ref message);
        }
    }
}
