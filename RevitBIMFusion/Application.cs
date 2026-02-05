using CommonUtils.Hosting;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitBIMFusion.Infrastructure.Ui;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    private ILogger? _logger;

    public override void OnStartup()
    {
        try
        {
            ServiceProviderHost.Initialize(ServiceCollectionBuilder.Build());
            ILoggerFactory loggerFactory = ServiceProviderHost.GetRequiredService<ILoggerFactory>();
            _logger = loggerFactory.CreateLogger<Application>();
            RibbonPanelBuilder.Create(Application);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Ошибка при запуске: {Message}", ex.Message);
        }
    }

    public override void OnShutdown()
    {
        try
        {
            ServiceProviderHost.Stop();
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Ошибка при остановке: {Message}", ex.Message);
        }
    }
}
