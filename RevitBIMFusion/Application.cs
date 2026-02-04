using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands.Dispatched;
using RevitBIMFusion.Infrastructure.Availability;
using RevitBIMFusion.Infrastructure.Hosting;
using RevitUtils.Helpers;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        try
        {
            ServiceProviderAccessor.Configure(() =>
            {
                ServiceProviderHost.Start();
                return ServiceProviderHost.Services;
            });
            CreateRibbon();
        }
        catch (Exception ex)
        {
            DialogHelper.ShowError("Ошибка при загрузке плагина", ex.Message);
        }
    }

    public override void OnShutdown()
    {
        ServiceProviderAccessor.Reset();
        ServiceProviderHost.Stop();
    }


    private void CreateRibbon()
    {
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
    }



}