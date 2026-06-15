using Autodesk.Revit.UI;
using CommonUtils.Helpers;
using CommonUtils.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nice3point.Revit.Toolkit.External;

namespace CommonUtils.Commands;

/// <summary>
/// Маршрутизирует вызов <see cref="ExternalCommand"/> к типизированному
/// обработчику, зарегистрированному в DI.
/// </summary>
/// <remarks>
/// Ответственность:
/// <list type="bullet">
///   <item>Создание DI scope.</item>
///   <item>Резолв <typeparamref name="THandler"/> через <c>GetRequiredService</c>.</item>
///   <item>Захват <see cref="CommandContext"/>.</item>
///   <item>Перехват исключений из handler-а.</item>
///   <item>Структурное логирование старта/конца/сбоя.</item>
///   <item>Опциональное копирование результата в буфер обмена
///         при наличии <see cref="CopyResultToClipboardAttribute"/>.</item>
/// </list>
/// НЕ выполняет: транзакции, форматирование сообщений, валидацию входных данных —
/// это задача handler-а.
/// </remarks>
/// <typeparam name="THandler">Тип обработчика команды, зарегистрированного в DI.</typeparam>
public abstract class DispatchedRevitCommand<THandler> : ExternalCommand
    where THandler : class, ICommandHandler
{
    private ILogger? _logger;

    protected virtual IServiceProvider GetServiceProvider()
        => ServiceProviderHost.Services
           ?? throw new InvalidOperationException("Service provider is not initialized.");

    public override void Execute()
    {
        string commandName = GetType().Name;
        ILogger logger = ResolveLogger();
        logger.LogDebug("Command {Command} started", commandName);

        CommandContext context;
        try
        {
#if REVIT2019
            // В REVIT2019 нет статического Nice3point.Context.UiApplication.
            // База ExternalCommand кладёт UIApplication в instance-property
            // до вызова parameterless Execute().
            UIApplication uiapp = UiApplication
                ?? throw new InvalidOperationException("No active UI application.");
            context = CommandContext.Capture(commandName, uiapp);
#else
            context = CommandContext.Capture(commandName);
#endif
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command {Command} failed to capture context", commandName);
            Result = Result.Failed;
            ErrorMessage = ex.Message;
            return;
        }

        using IServiceScope scope = GetServiceProvider().CreateScope();
        THandler handler = scope.ServiceProvider.GetRequiredService<THandler>();

        try
        {
            Result = handler.Execute(context, out string message);
            ErrorMessage = message;
            logger.LogDebug("Command {Command} completed with {Result}", commandName, Result);

            if (GetType().IsDefined(typeof(CopyResultToClipboardAttribute), inherit: false))
            {
                StringHelper.CopyToClipboard(message);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command {Command} threw", commandName);
            Result = Result.Failed;
            ErrorMessage = ex.Message;
        }
    }

    private ILogger ResolveLogger()
    {
        if (_logger is not null) return _logger;
        try
        {
            ILoggerFactory factory = GetServiceProvider().GetService<ILoggerFactory>()
                ?? NullLoggerFactory.Instance;
            _logger = factory.CreateLogger(GetType());
        }
        catch
        {
            _logger = NullLoggerFactory.Instance.CreateLogger(GetType());
        }
        return _logger;
    }
}
