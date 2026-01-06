using System.Runtime.Versioning;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands;
using RevitBIMFusion.Infrastructure;

namespace RevitBIMFusion;

[UsedImplicitly]
[SupportedOSPlatform("windows")]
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
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");

        TaskDialog.Show("RevitBIMFusion", "RevitBIMFusion loaded successfully.");
    }


}