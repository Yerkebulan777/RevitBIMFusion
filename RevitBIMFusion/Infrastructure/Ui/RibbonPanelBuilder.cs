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

        // Тестовые кнопки: выбор .rvt вручную → запуск команды через боевой WorkerCommandHandler.
        AddTestButton(panel, assemblyLocation, "Test PDF", typeof(TestPdfCommand), "Select a RVT file and test PDF export.");
        AddTestButton(panel, assemblyLocation, "Test DWG", typeof(TestDwgCommand), "Select a RVT file and test DWG export.");
        AddTestButton(panel, assemblyLocation, "Test NWC", typeof(TestNwcCommand), "Select a RVT file and test NWC export.");
        AddTestButton(panel, assemblyLocation, "Test IFC", typeof(TestIfcCommand), "Select a RVT file and test IFC export.");
        AddTestButton(panel, assemblyLocation, "Test DATA", typeof(TestDataCommand), "Select a RVT file and test DATA export.");
    }


    private static void AddTestButton(RibbonPanel panel, string assemblyLocation, string text, Type commandType, string toolTip)
    {
        var data = new PushButtonData(commandType.Name, text, assemblyLocation, commandType.FullName)
        {
            AvailabilityClassName = typeof(WorkerAvailability).FullName,
            ToolTip = toolTip
        };

        _ = panel.AddItem(data);
    }


}
