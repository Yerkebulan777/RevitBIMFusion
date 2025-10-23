using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher : ICommandDispatcher
{
    private readonly IReadOnlyDictionary<string, RevitCommandDescriptor> _descriptors;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<CommandDispatcher> _logger;

    public CommandDispatcher(
        IEnumerable<RevitCommandDescriptor> descriptors,
        IServiceScopeFactory scopeFactory,
        ILogger<CommandDispatcher> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));

        _descriptors = descriptors?.ToDictionary(d => d.CommandId)
                       ?? new Dictionary<string, RevitCommandDescriptor>();
    }

    public Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            if (!_descriptors.TryGetValue(commandId, out RevitCommandDescriptor descriptor))
            {
                string error = $"Command '{commandId}' is not registered.";
                _logger.LogError(error);
                message = error;
                return Result.Failed;
            }

            using IServiceScope scope = _scopeFactory.CreateScope();
            object handlerInstance = scope.ServiceProvider.GetRequiredService(descriptor.HandlerType);

            if (handlerInstance is not IRevitCommandHandler handler)
            {
                string typeError = $"Resolved handler '{descriptor.HandlerType.FullName}' for command '{commandId}' does not implement {nameof(IRevitCommandHandler)}.";
                _logger.LogError(typeError);
                message = typeError;
                return Result.Failed;
            }

            var context = new RevitCommandContext(commandId, commandData, elements, scope.ServiceProvider)
            {
                Message = message
            };

            Result handlerResult = handler.Execute(context);
            message = context.Message;
            return handlerResult;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An unhandled exception occurred while executing command '{CommandId}'.", commandId);
            message = $"An unexpected error occurred: {ex.Message}";
            return Result.Failed;
        }
    }
}