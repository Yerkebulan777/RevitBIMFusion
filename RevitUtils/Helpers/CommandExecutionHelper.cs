using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>
/// Устраняет дублирование:
/// фабрика логгера и обработка исключений команды.
/// фабрика логгера и обработка исключений команды.
/// </summary>
public static class CommandExecutionHelper
{
    /// <summary>
    /// Пытается получить ILogger<T> для категории.
    /// Не бросает исключения — логгер опционален (возвращает null при сбое).
    /// </summary>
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

    /// <summary>
    /// Логирует исключение команды через ILogger<T>,
    /// устанавливает message в ex.Message
    /// и возвращает Result.Failed.
    /// </summary>
    public static Result HandleCommandFailure<T>(Exception ex, ref string message) where T : class
    {
        ILogger<T>? logger = TryGetLogger<T>();
        logger?.LogError(ex, "Command {Handler} failed", typeof(T).Name);
        message = ex.Message;
        return Result.Failed;
    }
}
