using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceProvider serviceProvider, ILogger<CommandDispatcher> logger) : ICommandDispatcher
{
    private readonly IServiceProvider _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
    private readonly ILogger<CommandDispatcher> _logger = logger ?? throw new ArgumentException(nameof(logger));

    public Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            // Валидация входных данных
            if (string.IsNullOrWhiteSpace(commandId))
            {
                message = "Command ID cannot be null or empty.";
                _logger?.LogError("Execute failed: {message}", message);
                return Result.Failed;
            }

            if (commandData == null)
            {
                message = "Command data cannot be null.";
                _logger?.LogError("Execute failed: {message}", message);
                return Result.Failed;
            }

            using IServiceScope scope = _serviceProvider.CreateScope();

            // Получение обработчика через keyed service
            ICommandHandler? handler = scope.ServiceProvider.GetKeyedService<ICommandHandler>(commandId);

            if (handler == null)
            {
                message = $"Command handler for '{commandId}' is not registered.";
                _logger?.LogWarning("Execute failed: {message}", message);
                return Result.Failed;
            }

            _logger?.LogInformation("Executing command: {commandId}", commandId);

            // Создание контекста команды
            CommandContext context = new(commandId, commandData, elements, scope.ServiceProvider)
            {
                Message = message ?? string.Empty
            };

            // Выполнение команды
            Result result = handler.Execute(context);
            message = context.Message;

            if (result == Result.Succeeded)
            {
                _logger?.LogInformation("Command '{commandId}' succeeded.", commandId);
            }
            else if (result == Result.Failed)
            {
                _logger?.LogWarning("Command '{commandId}' failed. Message: {message}", commandId, message);
            }

            return result;
        }
        catch (OperationCanceledException ex)
        {
            message = "Command execution was cancelled.";
            _logger?.LogWarning(ex, "Command execution cancelled: {commandId}", commandId);
            return Result.Failed;
        }
        catch (InvalidOperationException ex)
        {
            message = ex.Message;
            _logger?.LogError(ex, "Invalid operation during command execution: {commandId}", commandId);
            return Result.Failed;
        }
        catch (Exception ex)
        {
            message = $"Command execution failed: {ex.Message}";
            _logger?.LogError(ex, "Unexpected error executing command: {commandId}", commandId);
            return Result.Failed;
        }
    }
}
