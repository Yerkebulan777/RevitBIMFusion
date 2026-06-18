using System.Reflection;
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
        using (ToolkitResolveScope.Enter(GetType()))
        {
            return ExecuteCore(commandData, ref message, elements);
        }
    }

    private static Result ExecuteCore(ExternalCommandData commandData, ref string message, ElementSet elements)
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

/// <summary>
/// Reflective bridge to <c>Nice3point.Revit.Toolkit.Helpers.ResolveHelper.BeginAssemblyResolveScope</c>.
/// </summary>
/// <remarks>
/// <para>
/// Wraps every dispatched command in a dependency-resolution scope so that assemblies living
/// in the add-in folder are picked up by the CLR/FX loader without manual probing.
/// </para>
/// <para>
/// The call goes through reflection because the method exists in <c>Nice3point.Revit.Toolkit
/// 2023.0.0+</c> but is absent in the <c>2019.x</c> packages compiled against .NET Framework 4.7.
/// When the API is missing (R19), <see cref="Enter"/> returns a no-op disposable, so the
/// command runs exactly as it did before the scope was added.
/// </para>
/// </remarks>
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
