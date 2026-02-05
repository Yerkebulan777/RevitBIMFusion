using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    ILogger? logger;

    public override void OnStartup()
    {
        try
        {
            ILoggerFactory loggerFactory = ServiceProviderHost.Start();
            ServiceProviderAccessor.Set(ServiceProviderHost.Services);
            logger = loggerFactory.CreateLogger<Application>();
            RibbonPanelBuilder.Create(Application);
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, $"Ошибка: {ex.Message}");
        }
    }

    public override void OnShutdown()
    {
        try
        {
            ServiceProviderAccessor.Reset();
            ServiceProviderHost.Stop();
        }
        catch (Exception ex)
        {
            logger?.LogError(ex, $"Ошибка: {ex.Message}");
        }
    }
}