using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RevitBoost.Infrastructure.Commands;
using RevitUtils;
using System.Text;

namespace RevitBIMFusion.Infrastructure.Commands;

public sealed class CommandDispatcher(IRevitCommandCatalog catalog, IServiceScopeFactory scopeFactory, ILogger<CommandDispatcher> logger, IErrorHandlerMiddleware errorHandlerMiddleware) : ICommandDispatcher
{
    public Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        var messageWrapper = new MessageWrapper { Value = message };
        var result = errorHandlerMiddleware.Execute(() =>
        {
            if (!catalog.TryGetDescriptor(commandId, out RevitCommandDescriptor descriptor))
            {
                string error = $"Command '{commandId}' is not registered.";
                logger.LogError(error);
                messageWrapper.Value = error;
                return Result.Failed;
            }

            using IServiceScope scope = scopeFactory.CreateScope();
            object handlerInstance = scope.ServiceProvider.GetRequiredService(descriptor.HandlerType);

            if (handlerInstance is not IRevitCommandHandler handler)
            {
                string typeError = $"Resolved handler '{descriptor.HandlerType.FullName}' for command '{commandId}' does not implement {nameof(IRevitCommandHandler)}.";
                logger.LogError(typeError);
                messageWrapper.Value = typeError;
                return Result.Failed;
            }

            var context = new RevitCommandContext(commandId, commandData, elements, scope.ServiceProvider)
            {
                Message = messageWrapper.Value
            };

            Result handlerResult = handler.Execute(context);
            messageWrapper.Value = context.Message ?? messageWrapper.Value;
            return handlerResult;
        }, commandId, messageWrapper, elements);

        message = messageWrapper.Value;
        return result;
    }
}
