using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using RevitUtils.Helpers;
using System.Reflection;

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

/// <summary>Рефлективный мост к Nice3point.Revit.Toolkit для резолва сборок.</summary>
internal static class ToolkitResolveScope
{
    private static readonly MethodInfo? BeginScopeMethod = ResolveBeginScopeMethod();

    public static IDisposable Enter(Type commandType)
    {
        if (BeginScopeMethod is null)
        {
            return NoOpDisposable.Instance;
        }

        try
        {
            return (BeginScopeMethod.Invoke(null, new object[] { commandType }) as IDisposable) ?? NoOpDisposable.Instance;
        }
        catch
        {
            return NoOpDisposable.Instance;
        }
    }

    private static MethodInfo? ResolveBeginScopeMethod()
    {
        try
        {
            var helperType = Type.GetType("Nice3point.Revit.Toolkit.Helpers.ResolveHelper, Nice3point.Revit.Toolkit");
            return helperType?.GetMethod("BeginAssemblyResolveScope", new[] { typeof(Type) });
        }
        catch
        {
            return null;
        }
    }

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }
}
