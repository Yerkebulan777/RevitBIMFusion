using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using CommonUtils.Commands;
using CommonUtils.Logging;
using DrawingExportModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure;
using RevitBIMFusion.Infrastructure.Ui;
using RevitUtils.Helpers;
using RevitUtils.Hosting;
using System.IO;
using WorkerBridge.Commands;
using WorkerBridge.Core;
using WorkerBridge.Services;

namespace RevitBIMFusion;

public sealed class Application : ExternalApplication
{
    private Autodesk.Revit.UI.ExternalEvent? _workerEvent;

    public override void OnStartup()
    {
        AssemblyResolver.Install();
        AbortOnIncompleteDeploy();

        try
        {
            AppServices.Initialize();
            RibbonPanelBuilder.Create(Application);
            TaskScheduler.UnobservedTaskException += LogUnobservedTaskException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            if (TaskFilePathResolver.TryResolveEnvTaskFile(out _))
            {
                _workerEvent = Autodesk.Revit.UI.ExternalEvent.Create(new WorkerEventHandler());
                Application.Idling += RaiseWorkerEvent;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
        }
    }


    /// <summary>
    /// Проверяет, что рядом с add-in есть нужные сборки. Неполный деплой раньше проявлялся только
    /// в рантайме (PDF merge падал на itextsharp после минут печати), а headless-воркер отдавал
    /// Failed вместо результата. Headless: пишет Failed и завершает процесс. Интерактив: только
    /// пишет в журнал — PDF сам вернёт понятную ошибку, остальные команды работают.
    /// </summary>
    private static void AbortOnIncompleteDeploy()
    {
        ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();
        string addinDir = Path.GetDirectoryName(typeof(Application).Assembly.Location) ?? string.Empty;

        IReadOnlyList<string> missing;
        try
        {
            missing = AssemblyResolver.FindMissingDependencies(PdfFilesMerger.AssemblyNames);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // Проверка целостности не должна сама быть причиной падения старта.
            logger.LogWarning(ex, "Deploy check skipped: {Dir}", addinDir);
            return;
        }

        if (missing.Count == 0)
        {
            logger.LogInformation("Deploy OK: {Dir}", addinDir);
            return;
        }

        logger.LogCritical("Deploy incomplete in {Dir}, missing: {Missing}", addinDir, string.Join(", ", missing));

        if (!TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
        {
            return;
        }

        string message = $"RevitBIMFusion: неполная установка add-in.\n\n"
            + $"Не найдены сборки: {string.Join(", ", missing)}\n\n"
            + "Пересоберите и переустановите add-in (при закрытом Revit).";

        WriteHeadlessFailure(taskFilePath!, message, logger);
        LogManager.Shutdown();
        RevitFileHelper.CloseRevitApplication(null);
    }


    /// <summary>
    /// Пишет Failed в result-файл до kill: убитый без результата процесс очередь видит как
    /// зависание, а не как отказ (WorkerCommandHandler дотуда уже не доходит).
    /// </summary>
    private static void WriteHeadlessFailure(string taskFilePath, string message, ILogger logger)
    {
        try
        {
            TaskFile task = TaskFileParser.Parse(taskFilePath);
            _ = ResultFileWriter.WriteSafe(task.ResultFilePath, ResultFile.Failed(message), logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Cannot write result for {TaskPath}", taskFilePath);
        }
    }


    // Idling запрещает менять ActiveView (см. WorkerBridge/AGENTS.md §Flow) — сама команда
    // выполняется через ExternalEvent, в полноценном API-контексте; Idling только поднимает флаг один раз.
    private void RaiseWorkerEvent(object? sender, IdlingEventArgs e)
    {
        Application.Idling -= RaiseWorkerEvent;
        _ = _workerEvent!.Raise();
    }


    public override void OnShutdown()
    {
        Application.Idling -= RaiseWorkerEvent;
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
    /// Flush логов через LogManager.Shutdown, затем убийство процесса в headless-режиме —
    /// единая точка kill-семантики для обоих глобальных обработчиков ошибок. Семантика унаследована от
    /// удалённого RevitProcessWatchdog: сообщение об ошибке уже записано вызывающим обработчиком,
    /// здесь остаётся только гарантировать, что оно попадёт на диск, и завершить процесс.
    /// </summary>
    private static void ShutdownLoggingAndKillInHeadless()
    {
        LogManager.Shutdown();
        RevitFileHelper.CloseRevitApplication(null);
    }



}


/// <summary>
/// Выполняет headless-команду воркера вне ограничений Idling: прямая смена активного вида
/// (нужна PDF-печати, см. RevitUtils/Helpers/ViewHelper.cs) запрещена внутри Idling-обработчика
/// и падает Autodesk.Revit.Exceptions.InvalidOperationException "Setting active view is temporarily
/// disabled" на каждом листе. ExternalEvent.Execute выполняется в полноценном API-контексте, где
/// это ограничение не действует.
/// </summary>
file sealed class WorkerEventHandler : IExternalEventHandler
{
    public void Execute(UIApplication application)
    {
        ILogger<Application> logger = LoggerFactory.CreateLogger<Application>();

        if (TaskFilePathResolver.TryResolveEnvTaskFile(out string? taskFilePath))
        {
            WorkerCommandHandler handler = HandlerRegistry.Resolve<WorkerCommandHandler>();
            Result result = handler.Execute(application, taskFilePath!, out string message);
            logger.LogInformation("Headless worker command finished: result={Result}, message={Message}", result, message);
        }
    }

    public string GetName() => "RevitBIMFusion.Worker";
}
