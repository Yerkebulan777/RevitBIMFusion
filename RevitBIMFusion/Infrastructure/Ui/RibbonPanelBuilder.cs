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

        // Экспорт активного документа: формат выбирается вкладками выпадающего списка кнопки.
        var exportButtonData = new SplitButtonData("Export", " Export ");
        SplitButton exportButton = (SplitButton)panel.AddItem(exportButtonData);

        exportButton.AddPushButton(CreateExportButton("ExportPdf", "PDF", typeof(ExportPdfCommand),
            "Export the active document's sheets to a merged PDF file."));
        exportButton.AddPushButton(CreateExportButton("ExportDwg", "DWG", typeof(ExportDwgCommand),
            "Export the active document's sheets to DWG files."));
        exportButton.AddPushButton(CreateExportButton("ExportNwc", "NWC", typeof(ExportNwcCommand),
            "Export the active document to a Navisworks NWC file."));
        exportButton.AddPushButton(CreateExportButton("ExportIfc", "IFC", typeof(ExportIfcCommand),
            "Export the active document to an IFC file."));
        exportButton.AddPushButton(CreateExportButton("ExportData", "DATA", typeof(ExportDataCommand),
            "Export the active document's element data to a Markdown snapshot."));

        var dimensionButtonData = new PushButtonData("AutoDimension", " Auto Dimension ", assemblyLocation, typeof(AutoDimensionCommand).FullName)
        {
            ToolTip = "Draw exterior and room debug lines on the active Floor Plan view."
        };

        _ = panel.AddItem(dimensionButtonData);
    }

    private static PushButtonData CreateExportButton(string name, string text, Type commandType, string toolTip)
    {
        return new PushButtonData(name, text, typeof(RibbonPanelBuilder).Assembly.Location, commandType.FullName)
        {
            AvailabilityClassName = typeof(ExportAvailability).FullName,
            ToolTip = toolTip,
        };
    }
}
