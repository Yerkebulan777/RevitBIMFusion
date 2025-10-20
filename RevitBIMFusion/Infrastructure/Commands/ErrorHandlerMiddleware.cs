
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using RevitUtils;
using System;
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
            logger.LogError(ex, "Unhandled exception during execution of command '{CommandId}'.", commandId);

            var errorMessage = new StringBuilder();
            errorMessage.AppendLine($"An unexpected error occurred while executing the command: {commandId}");
            errorMessage.AppendLine();
            errorMessage.AppendLine($"Error: {ex.Message}");
            errorMessage.AppendLine();
            errorMessage.AppendLine("For more details, please check the logs.");

            message.Value = errorMessage.ToString();

            try
            {
                DialogHelper.ShowError("Command Execution Error", message.Value);
            }
            catch
            {
                // Ignore if dialog cannot be shown
            }

            return Result.Failed;
        }
    }
}
