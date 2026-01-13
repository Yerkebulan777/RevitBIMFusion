using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands.Modules.Apartography;
using RevitBIMFusion.Commands.Modules.Example;
using RevitBIMFusion.Commands.Modules.SiteLayout;
using RevitBIMFusion.Infrastructure;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        ServiceProviderHost.Start();
        CreateRibbon();
    }

    public override void OnShutdown()
    {
        ServiceProviderHost.Stop();
    }


    private void CreateRibbon()
    {
        RibbonPanel panel = Application.CreatePanel("Commands", "RevitFusion");

        panel.AddPushButton<ApartographyDispatchedCommand>("Apartography")
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Автоматическая квартирография");

        panel.AddPushButton<SiteLayoutDispatchedCommand>("SiteLayout")
             .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
             .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
             .SetToolTip("Концептуальная посадка зданий и соружений");

        panel.AddPushButton<ExampleAboutDispatchedCommand>("About")
             .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
             .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
             .SetToolTip("Информация о плагине");

    }



}