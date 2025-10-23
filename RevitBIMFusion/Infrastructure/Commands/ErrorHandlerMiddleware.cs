using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using RevitUtils;
using System.Text;

namespace RevitBIMFusion.Commands;

public class ErrorHandlerMiddleware(ILogger<ErrorHandlerMiddleware> logger) : IErrorHandlerMiddleware
{
    public Result Execute(Func<Result> action, string commandId, ref string message, ElementSet elements)
    {
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            StringBuilder errorMessage = new();
            errorMessage.AppendLine($"Command: {commandId}");
            errorMessage.AppendLine($"Error: {ex.Message}");
            message = errorMessage.ToString();

            logger.LogError(ex, message);

            DialogHelper.ShowError("Command Execution Error", message);

            return Result.Failed;
        }
    }
}
