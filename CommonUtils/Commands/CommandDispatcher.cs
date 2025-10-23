using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IEnumerable<CommandDescriptor> descriptors, IServiceScopeFactory scopeFactory, ILogger<CommandDispatcher> logger) : ICommandDispatcher
{
    private readonly IReadOnlyDictionary<string, CommandDescriptor> _descriptors = descriptors != null ? descriptors.ToDictionary(d => d.CommandId)! : throw new ArgumentException();
    private readonly IServiceScopeFactory _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
    private readonly ILogger<CommandDispatcher> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            if (_descriptors.TryGetValue(commandId, out CommandDescriptor descriptor))
            {
                using IServiceScope scope = _scopeFactory.CreateScope();

                object handlerInstance = scope.ServiceProvider.GetRequiredService(descriptor.HandlerType);

                if (handlerInstance is ICommandHandler handler)
                {
                    RevitCommandContext context = new(commandId, commandData, elements, scope.ServiceProvider)
                    {
                        Message = message
                    };

                    Result handlerResult = handler.Execute(context);
                    message = context.Message;
                    return handlerResult;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An unhandled exception occurred while executing command '{CommandId}'.", commandId);
            message = $"An unexpected error occurred: {ex.Message}";
            return Result.Failed;
        }

        message = $"Command '{commandId}' is not registered.";
        _logger.LogError(message);
        return Result.Failed;



    }
}