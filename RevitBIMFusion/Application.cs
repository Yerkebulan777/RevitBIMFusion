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
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Failed to initialize RevitBIMFusion application.", ex);
        }
    }

    public override void OnShutdown()
    {
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

        // Статус последней команды (Done/Failed/Cancelled) или null, если команда не выполнялась
        // (например, интерактивный запуск с последующим закрытием Revit).
        string? status = SessionStatus.Last;
        string suffix = status is null ? string.Empty : $" ({status})";

        BimLogManager.WriteBanner($"Session stopped{suffix} | {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        BimLogManager.Shutdown();
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs args)
    {
        try
        {
            ILogger<Application> logger = AppLoggerFactory.CreateLogger<Application>();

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
