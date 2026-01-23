using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceProvider serviceProvider, ILogger<CommandDispatcher> logger)
{
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    private readonly ILogger<CommandDispatcher> _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    public Result Execute(string commandKey, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        using IServiceScope scope = _serviceProvider.CreateScope();

        ICommandHandler? handler = scope.ServiceProvider.GetKeyedService<ICommandHandler>(commandKey);
        if (handler is null)
        {
            message = $"Handler for command '{commandKey}' not found.";
            return Result.Failed;
        }

        CommandContext context = new(commandData, elements);

        try
        {
            _logger.LogInformation("Executing command: {commandKey}", commandKey);
            CommandResult result = handler.Execute(context);
            message = result.Message;
            return result.Result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error executing command: {commandKey}", commandKey);
            message = ex.Message;
            return Result.Failed;
        }
    }
}
