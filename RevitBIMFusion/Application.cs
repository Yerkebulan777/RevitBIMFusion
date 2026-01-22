using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands.Dispatched;
using RevitBIMFusion.Infrastructure.Hosting;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        try
        {
            ServiceProviderHost.Start();
            CreateRibbon();
        }
        catch (Exception ex)
        {
            TaskDialog.Show("RevitBIMFusion", $"Ошибка при загрузке плагина: {ex.Message}");
        }
    }

    public override void OnShutdown()
    {
        ServiceProviderHost.Stop();
    }


    private void CreateRibbon()
    {
        RibbonPanel panel = Application.CreatePanel("Commands", "RevitBIMFusion");

        _ = panel.AddPushButton<ApartographyDispatchedCommand>("Apartography")
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Автоматическая квартирография");

        _ = panel.AddPushButton<SiteLayoutDispatchedCommand>("SiteLayout")
             .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
             .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
             .SetToolTip("Концептуальная посадка зданий и соружений");

        _ = panel.AddPushButton<ExampleAboutDispatchedCommand>("About")
             .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
             .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
             .SetToolTip("Информация о плагине");
    }



}