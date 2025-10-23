using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Logger;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceProvider serviceProvider, ILogger<CommandDispatcher> logger) : ICommandDispatcher
{
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    private readonly ILogger<CommandDispatcher> _logger = logger ?? throw new ArgumentException(nameof(logger));

    public Result Execute(string commandKey, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            using IServiceScope scope = _serviceProvider.CreateScope();

            message = $"Handler for command '{commandKey}' not found.";

            ICommandHandler? handler = scope.ServiceProvider.GetKeyedService<ICommandHandler>(commandKey);

            if (handler is not null)
            {
                _logger?.LogInformation("Executing command: {commandKey}", commandKey);

                IModuleLogger moduleLogger = ModuleLogger.Create<CommandDispatcher>();

                CommandContext context = new(commandKey, commandData, elements, scope.ServiceProvider, moduleLogger)
                {
                    Message = message ?? string.Empty
                };

                Result result = handler.Execute(context);

                message = context.Message;

                return result;
            }

            return Result.Failed;
        }
        catch (Exception ex)
        {
            message = $"Command execution failed: {ex.Message}";
            _logger?.LogError(ex, "Unexpected error executing command: {commandKey}", commandKey);
            return Result.Failed;
        }
    }
}
