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


    private static void ShutdownLoggingAndKillInHeadless()
    {
        LogManager.Shutdown();
        RevitFileHelper.CloseRevitApplication(null);
    }



}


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
