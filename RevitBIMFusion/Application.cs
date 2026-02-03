using Autodesk.Revit.UI;
using CommonUtils.Commands;
using Nice3point.Revit.Toolkit.External;
using RevitBIMFusion.Commands.Dispatched;
using RevitBIMFusion.Infrastructure.Availability;
using RevitBIMFusion.Infrastructure.Hosting;
using System.Windows;

namespace RevitBIMFusion;

[UsedImplicitly]
public class Application : ExternalApplication
{
    public override void OnStartup()
    {
        try
        {
            ServiceProviderHost.Start();
            ServiceProviderAccessor.Initialize(ServiceProviderHost.Services);
            CreateRibbon();
        }
        catch (Exception ex)
        {
            ShowMessage($"Ошибка при загрузке плагина: /n{ex}");
        }
    }

    public override void OnShutdown()
    {
        ServiceProviderAccessor.Reset();
        ServiceProviderHost.Stop();
    }


    private void CreateRibbon()
    {
        RibbonPanel panel = this.Application.CreatePanel("Commands", "RevitBIMFusion");

        Nice3point.Revit.Extensions.RibbonExtensions.AddPushButton<ApartographyDispatchedCommand>(panel, "Apartography")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Автоматическая квартирография");

        Nice3point.Revit.Extensions.RibbonExtensions.AddPushButton<SiteLayoutDispatchedCommand>(panel, " SiteLayout ")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Концептуальная посадка зданий");

        Nice3point.Revit.Extensions.RibbonExtensions.AddPushButton<ExampleAboutDispatchedCommand>(panel, "    About    ")
            .SetAvailabilityController<ProjectAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Информация о плагине");
    }

    private static void ShowMessage(string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                Clipboard.SetText(text);
            }
            finally
            {
                TaskDialog.Show("RevitBIMFusion", text);
            }
        }
    }



}