using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;

namespace CommonUtils.Commands;

public sealed class CommandDispatcher(IServiceProvider serviceProvider) : ICommandDispatcher
{
    private readonly IServiceProvider _serviceProvider = serviceProvider;

    public Result Execute(string commandId, ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            using IServiceScope scope = _serviceProvider.CreateScope();
            
            // Получение обработчика через фабрику
            var handler = GetHandler(scope.ServiceProvider, commandId);
            if (handler == null)
            {
                message = $"Command '{commandId}' is not registered.";
                return Result.Failed;
            }

            var context = new RevitCommandContext(commandId, commandData, elements, scope.ServiceProvider)
            {
                Message = message ?? string.Empty
            };

            var result = handler.Execute(context);
            message = context.Message;
            return result;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return Result.Failed;
        }
    }

    private ICommandHandler GetHandler(IServiceProvider services, string commandId)
    {
        // Простая фабрика команд - в реальном приложении используйте реальные типы
        return commandId switch
        {
            _ => null
        };
    }
}
