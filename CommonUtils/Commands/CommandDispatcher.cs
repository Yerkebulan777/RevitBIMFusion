using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceProvider serviceProvider, ILogger<CommandDispatcher> logger) : ICommandDispatcher
{
    private readonly IServiceProvider _serviceProvider = serviceProvider is not null ? serviceProvider : throw new ArgumentNullException(nameof(serviceProvider));
    private readonly ILogger<CommandDispatcher> _logger = logger is not null ? logger : throw new ArgumentNullException(nameof(logger));

    public Result Execute(string commandKey, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            using IServiceScope scope = _serviceProvider.CreateScope();

            message = $"Handler for command '{commandKey}' not found.";

            ICommandHandler? handler = scope.ServiceProvider.GetKeyedService<ICommandHandler>(commandKey);

            if (handler is not null)
            {
                _logger.LogInformation("Executing command: {commandKey}", commandKey);

                CommandContext context = new(commandKey, commandData, elements, scope.ServiceProvider, _logger)
                {
                    Message = string.Empty
                };

                handler.Execute(context);

                message = context.Message;

                return context.Result;
            }

            return Result.Failed;
        }
        catch (Exception ex)
        {
            message = $"Command execution failed: {ex.Message}";
            _logger.LogError(ex, "Unexpected error executing command: {commandKey}", commandKey);
            return Result.Failed;
        }
    }
}
