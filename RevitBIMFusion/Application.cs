using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using CommonUtils.Commands;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure;
using RevitBIMFusion.Infrastructure.Ui;
using RevitUtils.Helpers;
using RevitUtils.Hosting;
using WorkerBridge.Commands;
using WorkerBridge.Services;

namespace RevitBIMFusion;

public sealed class Application : ExternalApplication
{
    public override void OnStartup()
    {
        AssemblyResolver.Install();

        try
        {
            AppServices.Initialize();
            RibbonPanelBuilder.Create(Application);
            TaskScheduler.UnobservedTaskException += LogUnobservedTaskException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
            {
                Application.Idling += RunWorkerCommand;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
        }
    }


    private void RunWorkerCommand(object? sender, IdlingEventArgs e)
    {
        Application.Idling -= RunWorkerCommand;

        ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

        if (sender is not UIApplication uiApplication)
        {
            logger.LogError("Headless handoff aborted: Idling sender is not UIApplication");
            return;
        }

        if (TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
        {
            WorkerCommandHandler handler = HandlerRegistry.Resolve<WorkerCommandHandler>();
            Result result = handler.Execute(uiApplication, taskFilePath!, isHeadless: true, out string message);
            logger.LogInformation("Headless worker command finished: result={Result}, message={Message}", result, message);
        }
    }


    public override void OnShutdown()
    {
        Application.Idling -= RunWorkerCommand;
        TaskScheduler.UnobservedTaskException -= LogUnobservedTaskException;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
    }


    private static void LogUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        try
        {
            ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

            if (args.Exception is AggregateException aggregateEx)
            {
                foreach (Exception innerEx in aggregateEx.InnerExceptions)
                {
                    logger.LogError(innerEx, "Unobserved task exception");
                }
            }
            else
            {
                logger.LogError(args.Exception, "Unobserved task exception");
            }
        }
        finally
        {
            // Headless: убиваем процесс после flush — аналогично watchdog.
            // Интерактив: отмечаем исключение наблюдённым, чтобы не ронять Revit.
            if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
            {
                ShutdownLoggingAndKillInHeadless();
            }
            else
            {
                LogManager.Shutdown();
                args.SetObserved();
            }
        }
    }


    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

            if (e.ExceptionObject is Exception ex)
            {
                logger.LogCritical(ex, "Unhandled AppDomain exception; terminating={IsTerminating}", e.IsTerminating);
            }
            else
            {
                logger.LogCritical("Unhandled AppDomain exception (non-Exception); terminating={IsTerminating}", e.IsTerminating);
            }
        }
        finally
        {
            // Headless: убиваем процесс после flush — аналогично watchdog.
            // Интерактив: только flush логов; Revit сам покажет свой краш-диалог.
            if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
            {
                ShutdownLoggingAndKillInHeadless();
            }
            else
            {
                LogManager.Shutdown();
            }
        }
    }


    /// <summary>
    /// Flush логов через <see cref="LogManager.Shutdown"/>, затем убийство процесса в headless-режиме —
    /// единая точка kill-семантики для обоих глобальных обработчиков ошибок. Семантика унаследована от
    /// удалённого <c>RevitProcessWatchdog</c>: сообщение об ошибке уже записано вызывающим обработчиком,
    /// здесь остаётся только гарантировать, что оно попадёт на диск, и завершить процесс.
    /// </summary>
    private static void ShutdownLoggingAndKillInHeadless()
    {
        LogManager.Shutdown();
        RevitFileHelper.CloseRevitApplication(null);
    }



}
