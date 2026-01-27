using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Nice3point.Revit.Toolkit.External;

namespace CommonUtils.Commands;

/// <summary>
/// Generic base class for Revit external commands that dispatch to a typed handler.
/// Inherits from <see cref="ExternalCommand"/> to leverage RevitToolkit features:
/// automatic dependency resolution, property access (Document, UiDocument, etc.),
/// and dialog/failure suppression methods.
/// </summary>
/// <typeparam name="THandler">The type of command handler to resolve from DI.</typeparam>
public abstract class DispatchedRevitCommand<THandler> : ExternalCommand where THandler : class, ICommandHandler
{
    protected virtual IServiceProvider GetServiceProvider()
    {
        return ServiceProviderAccessor.Services ?? throw new InvalidOperationException("ServiceProviderAccessor.Services не инициализирован!");
    }

    public override void Execute()
    {
        IServiceProvider services = GetServiceProvider();
        using IServiceScope scope = services.CreateScope();
        THandler? handler = scope.ServiceProvider.GetService<THandler>();

        if (handler is not null)
        {
            CommandContext context = new();
            Result result = handler.Execute(context, out string message);
            ErrorMessage = message;
            Result = result;
        }
        else
        {
            ErrorMessage = $"Handler '{typeof(THandler).Name}' not registered.";
            Result = Result.Failed;
        }
    }
}
