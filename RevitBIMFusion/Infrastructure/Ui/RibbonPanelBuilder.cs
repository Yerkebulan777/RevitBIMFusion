using Autodesk.Revit.UI;
using RevitBIMFusion.Commands.Dispatched;
using RevitBIMFusion.Infrastructure.Availability;

namespace RevitBIMFusion.Infrastructure.Ui;

internal static class RibbonPanelBuilder
{
    public static void Create(UIControlledApplication application)
    {
        if (application is null)
        {
            throw new ArgumentNullException(nameof(application));
        }

        RibbonPanel panel = application.CreatePanel("Commands", "RevitBIMFusion");

        panel.AddPushButton<SiteLayoutDispatchedCommand>(" SiteLayout ")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Концептуальная посадка зданий");

        //panel.AddPushButton<ApartographyDispatchedCommand>("Apartography")
        //    .SetAvailabilityController<GraphicalViewAvailabilityController>()
        //    .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
        //    .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
        //    .SetToolTip("Автоматическая квартирография");



    }
}
