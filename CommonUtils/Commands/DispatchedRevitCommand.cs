using Autodesk.Revit.UI;
using CommonUtils.Helpers;
using CommonUtils.Hosting;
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
        return ServiceProviderHost.Services ?? throw new InvalidOperationException("Service provider is not initialized.");
    }

    public override void Execute()
    {
        CommandContext context = new();
        IServiceProvider services = GetServiceProvider();
        using IServiceScope scope = services.CreateScope();
        THandler? handler = scope.ServiceProvider.GetService<THandler>();
        if (handler is null)
        {
            throw new InvalidOperationException($"{typeof(THandler).FullName} �� ��������������� � ���������� DI.");
        }
        Result result = handler.Execute(context, out string message);
        StringHelper.CopyToClipboard(message);
        ErrorMessage = message;
        Result = result;
    }



}
