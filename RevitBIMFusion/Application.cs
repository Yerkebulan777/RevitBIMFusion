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

            // Headless handoff: Revit не поддерживает запуск IExternalCommand через CLI,
            // поэтому оркестратор передаёт TaskFile через env var и AddIn запускает handler
            // при первом Idling. См. Docs/BimPluginContract.md → "Revit Startup Handoff".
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
            try
            {
                WorkerCommandHandler handler = HandlerRegistry.Resolve<WorkerCommandHandler>();
                Result result = handler.Execute(uiApplication, taskFilePath!, isHeadless: true, out string message);
                logger.LogInformation("Headless worker command finished: result={Result}, message={Message}", result, message);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Headless worker command failed before completion");
                RevitFileHelper.CloseRevitApplication(uiApplication);
            }
        }

        logger.LogError("Headless handoff aborted: TaskFile disappeared or became invalid before Idling");
        RevitFileHelper.CloseRevitApplication(uiApplication);
        return;
    }


    public override void OnShutdown()
    {
        Application.Idling -= RunWorkerCommand;
        TaskScheduler.UnobservedTaskException -= LogUnobservedTaskException;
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
        }
        finally
        {
            LogManager.Shutdown();
            args.SetObserved();
        }
    }



}
