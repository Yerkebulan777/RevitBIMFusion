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
    private readonly object _loggerLock = new();

    protected virtual IServiceProvider GetServiceProvider()
        => ServiceProviderHost.Services
           ?? throw new InvalidOperationException("Service provider is not initialized.");

    [Obsolete]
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
            // ExternalCommand instance property UiApplication is set by the
            // Nice3point base class before parameterless Execute() is called.
            // Works on all target frameworks (R19, R23, R26) without conditional
            // compilation. On R19 the static Nice3point.Context.UiApplication is
            // unavailable, so the instance property is the only reliable source.
            UIApplication uiapp = UiApplication
                ?? throw new InvalidOperationException("No active UI application.");
            context = CommandContext.Capture(commandName, uiapp);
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
        // Double-check locking: avoid lock overhead on every Execute call once
        // the logger has been resolved, while keeping the resolve itself thread-safe
        // in case Revit reuses the command instance from multiple threads.
        ILogger? cached = _logger;
        if (cached is not null)
        {
            return cached;
        }

        lock (_loggerLock)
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
            catch (Exception ex)
            {
                // Best-effort fallback: log via Serilog static if available, then return a NullLogger
                // so the rest of Execute() doesn't NRE on the logger reference.
                Serilog.Log.Warning(ex, "Failed to resolve ILoggerFactory for {Command}; using NullLogger", GetType().Name);
                _logger = NullLoggerFactory.Instance.CreateLogger(GetType());
            }
            return _logger;
        }
    }
}
