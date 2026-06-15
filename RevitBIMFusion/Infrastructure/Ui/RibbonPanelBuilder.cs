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

        panel.AddPushButton<ExportModuleDispatchedCommand>(" Export ")
            .SetAvailabilityController<GraphicalViewAvailabilityController>()
            .SetImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon16.png")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Экспорт документации");

        panel.AddPushButton<WorkerDispatchedCommand>(" Worker ")
            .SetToolTip("Run a BIM command by the Worker contract (TaskFile/ResultFile JSON). Production: launched by Worker with a task-file CLI arg. Manual debug: pick a task JSON to simulate a Worker invocation.");



    }
}
