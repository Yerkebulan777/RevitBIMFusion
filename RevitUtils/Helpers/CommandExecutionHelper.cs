using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>
/// Устраняет дублирование между <see cref="RevitUtils.Commands.RevitCommand{THandler}"/>
/// и <see cref="RevitUtils.Commands.RevitApplicationCommand{THandler}"/>:
/// фабрика логгера и обработка исключений команды.
/// </summary>
public static class CommandExecutionHelper
{
    /// <summary>
    /// Пытается получить <see cref="ILogger{T}"/> для категории.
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
    /// Логирует исключение команды через <see cref="ILogger{T}"/>,
    /// устанавливает <paramref name="message"/> в <c>ex.Message</c>
    /// и возвращает <see cref="Result.Failed"/>.
    /// </summary>
    public static Result HandleCommandFailure<T>(Exception ex, ref string message) where T : class
    {
        ILogger<T>? logger = TryGetLogger<T>();
        logger?.LogError(ex, "Command {Handler} failed", typeof(T).Name);
        message = ex.Message;
        return Result.Failed;
    }
}
