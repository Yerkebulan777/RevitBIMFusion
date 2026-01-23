using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceProvider serviceProvider, ILogger<CommandDispatcher> logger)
{
    private readonly IServiceProvider _serviceProvider = serviceProvider is not null ? serviceProvider : throw new ArgumentNullException(nameof(serviceProvider));
    private readonly ILogger<CommandDispatcher> _logger = logger is not null ? logger : throw new ArgumentNullException(nameof(logger));

    public Result Execute(string commandKey, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        using IServiceScope scope = _serviceProvider.CreateScope();

        ICommandHandler? handler = scope.ServiceProvider.GetKeyedService<ICommandHandler>(commandKey);
        if (handler is null)
        {
            message = $"Handler for command '{commandKey}' not found.";
            return Result.Failed;
        }

        CommandContext context = new(commandKey, commandData, elements, scope.ServiceProvider, _logger);
        CommandResult result = new();

        try
        {
            _logger.LogInformation("Executing command: {commandKey}", commandKey);
            handler.Execute(context, result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error executing command: {commandKey}", commandKey);
            result.Message = ex.Message;
            result.Result = Result.Failed;
        }

        message = result.Message;
        return result.Result;
    }
}
