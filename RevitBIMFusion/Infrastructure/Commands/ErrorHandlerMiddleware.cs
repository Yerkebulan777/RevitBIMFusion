using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using RevitUtils;
using System.Text;

namespace RevitBIMFusion.Infrastructure.Commands;

public class ErrorHandlerMiddleware(ILogger<ErrorHandlerMiddleware> logger) : IErrorHandlerMiddleware
{
    public Result Execute(Func<Result> action, string commandId, MessageWrapper message, ElementSet elements)
    {
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            StringBuilder errorMessage = new();
            errorMessage.AppendLine($"Ñommand: {commandId}");
            errorMessage.AppendLine($"Error: {ex.Message}");
            message.Value = errorMessage.ToString();

            logger.LogError(ex, message.Value);

            DialogHelper.ShowError("Command Execution Error", message.Value);

            return Result.Failed;
        }
    }
}
