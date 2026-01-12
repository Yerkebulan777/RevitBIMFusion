using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands;
using RevitBIMFusion.Infrastructure;
using SiteLayout.Commands;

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
        RibbonPanel panel = Application.CreatePanel("Commands", "Fusion");

        panel.AddPushButton<ApartographyCommand>("Apartography")
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Квартирография");

        panel.AddPushButton<SiteLayoutCommand>("SiteLayout")
             .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
             .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
             .SetToolTip("Site Layout Command");

        TaskDialog.Show("RevitBIMFusion", "RevitBIMFusion loaded successfully");
    }



}