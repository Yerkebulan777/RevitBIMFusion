using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure;
using RevitBIMFusion.Infrastructure.Ui;
using RevitUtils.Hosting;

namespace RevitBIMFusion;

public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        AssemblyResolver.Install();

        try
        {
            AppServices.Initialize();
            RibbonPanelBuilder.Create(Application);
            // Подключите неотслеживаемые исключения задач к журналу.
            TaskScheduler.UnobservedTaskException += LogUnobservedTaskException;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
        }
    }

    public override void OnShutdown()
    {
        TaskScheduler.UnobservedTaskException -= LogUnobservedTaskException;
        LogManager.Shutdown();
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
            args.SetObserved();
        }
    }
}
