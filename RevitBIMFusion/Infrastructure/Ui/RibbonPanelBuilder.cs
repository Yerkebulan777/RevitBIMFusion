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
        string assemblyLocation = typeof(RibbonPanelBuilder).Assembly.Location;

        // Worker сам открывает RVT-файл и доступен без активного документа.
        var buttonData = new PushButtonData("Worker", " Worker ", assemblyLocation, typeof(WorkerCommand).FullName)
        {
            AvailabilityClassName = typeof(WorkerAvailability).FullName,
            ToolTip = "Run a BIM command by the Worker contract (TaskFile/ResultFile XML)."
        };

        _ = panel.AddItem(buttonData);

        var dimensionButtonData = new PushButtonData("AutoDimension", " Auto Dimension ", assemblyLocation, typeof(AutoDimensionCommand).FullName)
        {
            ToolTip = "Automatically dimension grids and exterior walls on the active Floor Plan view."
        };

        _ = panel.AddItem(dimensionButtonData);

        var testButtonData = new PushButtonData(nameof(TestExportCommand), " Test Export ", assemblyLocation, typeof(TestExportCommand).FullName)
        {
            AvailabilityClassName = typeof(WorkerAvailability).FullName,
            ToolTip = "Select export format and a RVT file, then run through WorkerCommandHandler."
        };

        _ = panel.AddItem(testButtonData);
    }
}
