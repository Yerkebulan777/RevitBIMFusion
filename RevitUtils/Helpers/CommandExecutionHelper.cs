using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class CommandExecutionHelper
{
    public static ILogger<T>? TryGetLogger<T>() where T : class
    {
        try
        {
            return LoggerFactory.CreateLogger<T>();
        }
        catch
        {
            return null;
        }
    }

    public static Result HandleCommandFailure<T>(Exception ex, ref string message) where T : class
    {
        ILogger<T>? logger = TryGetLogger<T>();
        logger?.LogError(ex, "Command {Handler} failed", typeof(T).Name);
        message = ex.Message;
        return Result.Failed;
    }
}
