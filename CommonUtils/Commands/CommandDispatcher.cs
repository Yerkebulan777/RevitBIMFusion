using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceScopeFactory scopeFactory, IErrorHandlerMiddleware errorHandler, ILogger<CommandDispatcher> logger) : ICommandDispatcher
{
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly IErrorHandlerMiddleware _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
    private readonly ILogger<CommandDispatcher> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        if (commandId is null)
        {
            throw new ArgumentNullException(nameof(commandId));
        }

        if (commandData is null)
        {
            throw new ArgumentNullException(nameof(commandData));
        }

        if (elements is null)
        {
            throw new ArgumentNullException(nameof(elements));
        }

        MessageWrapper messageWrapper = new()
        {
            Value = message ?? string.Empty
        };

        Result result = _errorHandler.Execute(() =>
        {
            using IServiceScope scope = _scopeFactory.CreateScope();

            ICommandHandler? handler = scope.ServiceProvider.GetKeyedService<ICommandHandler>(commandId);

            if (handler is null)
            {
                string notRegisteredMessage = $"Command '{commandId}' is not registered.";
                _logger.LogError(notRegisteredMessage);
                messageWrapper.Value = notRegisteredMessage;
                return Result.Failed;
            }

            RevitCommandContext context = new(commandId, commandData, elements, scope.ServiceProvider)
            {
                Message = messageWrapper.Value
            };

            Result handlerResult = handler.Execute(context);
            messageWrapper.Value = context.Message ?? string.Empty;
            return handlerResult;
        }, commandId, messageWrapper, elements);

        message = messageWrapper.Value;
        return result;
    }
}
