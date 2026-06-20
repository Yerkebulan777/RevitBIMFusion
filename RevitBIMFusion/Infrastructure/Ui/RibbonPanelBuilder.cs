using Autodesk.Revit.UI;
using Nice3point.Revit.Extensions.UI;
using RevitBIMFusion.Commands.Dispatched;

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

        // ponytail: single button — the only export path is the WorkerBridge.
        // Manual debug = pick a task JSON to simulate a Worker invocation.
        _ = panel.AddPushButton<WorkerCommand>(" Worker ")
            .SetToolTip("Run a BIM command by the Worker contract (TaskFile/ResultFile JSON). Production: launched by Worker with a task-file CLI arg. Manual debug: pick a task JSON to simulate a Worker invocation.");
    }
}
