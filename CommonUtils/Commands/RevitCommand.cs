using Autodesk.Revit.UI;
using CommonUtils.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Nice3point.Revit.Toolkit.External;
using Serilog.Context;
using System.Diagnostics;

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
/// </list>
/// НЕ выполняет: транзакции, форматирование сообщений, валидацию входных данных —
/// это задача handler-а.
/// </remarks>
/// <typeparam name="THandler">Тип обработчика команды, зарегистрированного в DI.</typeparam>
public abstract class RevitCommand<THandler> : ExternalCommand
    where THandler : class, ICommandHandler
{
    private ILogger? _logger;

    protected virtual IServiceProvider GetServiceProvider()
        => ServiceProviderHost.Services
           ?? throw new InvalidOperationException("Service provider is not initialized.");

    public override void Execute()
    {
        string commandName = GetType().Name;
        string commandId = Guid.NewGuid().ToString("N");
        ILogger logger = ResolveLogger();

        using IDisposable logScope = LogContext.PushProperty("CommandId", commandId);

        var sw = Stopwatch.StartNew();
        logger.LogDebug("Command {Command} started [Id={CommandId}]", commandName, commandId);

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
        THandler handler;
        try
        {
            handler = scope.ServiceProvider.GetRequiredService<THandler>();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Command {Command} failed to resolve handler {Handler}", commandName, typeof(THandler).Name);
            Result = Result.Failed;
            ErrorMessage = ex.Message;
            return;
        }

        try
        {
            Result = handler.Execute(context, out string message);
            ErrorMessage = message;
            sw.Stop();
            logger.LogInformation("Command {Command} completed with {Result} in {ElapsedMs}ms [Id={CommandId}]",
                commandName, Result, sw.ElapsedMilliseconds, commandId);
        }
        catch (Exception ex)
        {
            sw.Stop();
            logger.LogError(ex, "Command {Command} failed after {ElapsedMs}ms [Id={CommandId}]",
                commandName, sw.ElapsedMilliseconds, commandId);
            Result = Result.Failed;
            ErrorMessage = ex.Message;
        }
    }

    private ILogger ResolveLogger()
    {
        if (_logger is not null)
        {
            return _logger;
        }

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
