using Autodesk.Revit.UI;
using Nice3point.Revit.Extensions.UI;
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

        panel.AddPushButton<DwgCommand>(" DWG ")
            .SetAvailabilityController<ViewAvailability>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Экспорт листов в DWG");

        panel.AddPushButton<NwcCommand>(" NWC ")
            .SetAvailabilityController<ViewAvailability>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Экспорт 3D-вида в NWC (Navisworks)");

        panel.AddPushButton<PrinterPdfCommand>(" PDF ")
            .SetAvailabilityController<ViewAvailability>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Экспорт листов в PDF (Microsoft Print to PDF)");

        panel.AddPushButton<WorkerCommand>(" Worker ")
            .SetToolTip("Run a BIM command by the Worker contract (TaskFile/ResultFile JSON). Production: launched by Worker with a task-file CLI arg. Manual debug: pick a task JSON to simulate a Worker invocation.");
    }
}
