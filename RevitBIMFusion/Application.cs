using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands.Dispatched;
using RevitBIMFusion.Infrastructure.Availability;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitUtils.Helpers;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    ILogger? logger;

    public override void OnStartup()
    {
        try
        {
            ServiceProviderAccessor.Configure(() =>
            {
                ServiceProviderHost.Start();
                return ServiceProviderHost.Services;
            });

            logger = CreateRibbonPanel<Application>();
        }
        catch (Exception ex)
        {
            DialogHelper.ShowError("Ошибка: ", ex.Message, logger);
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


    private ILogger CreateRibbonPanel<T>()
    {
        ILogger<T> logger = ServiceProviderHost.GetService<ILogger<T>>()!;

        RibbonPanel panel = Application.CreatePanel("Commands", "RevitBIMFusion");

        panel.AddPushButton<ApartographyDispatchedCommand>("Apartography")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Автоматическая квартирография");

        panel.AddPushButton<SiteLayoutDispatchedCommand>(" SiteLayout ")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Концептуальная посадка зданий");

        panel.AddPushButton<ExampleAboutDispatchedCommand>("    About    ")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Информация о плагине");

        return logger;
    }



}