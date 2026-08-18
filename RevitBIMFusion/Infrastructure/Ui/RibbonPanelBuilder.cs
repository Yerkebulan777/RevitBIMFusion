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

        // Экспорт активного документа: формат выбирается пунктами выпадающего списка.
        // WHY: PulldownButton вместо SplitButton — у SplitButton лицо кнопки меняется на текст
        // последнего выбранного формата (CurrentButton), а сбросить его API не позволяет.
        PulldownButton exportButton = panel.AddPullDownButton("Export", "EXPORT");
        exportButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");

        exportButton.AddPushButton<ExportPdfCommand>("PDF")
            .SetAvailabilityController<ExportAvailability>()
            .SetToolTip("Export the active document's sheets to a merged PDF file.");
        exportButton.AddPushButton<ExportDwgCommand>("DWG")
            .SetAvailabilityController<ExportAvailability>()
            .SetToolTip("Export the active document's sheets to DWG files.");
        exportButton.AddPushButton<ExportNwcCommand>("NWC")
            .SetAvailabilityController<ExportAvailability>()
            .SetToolTip("Export the active document to a Navisworks NWC file.");
        exportButton.AddPushButton<ExportIfcCommand>("IFC")
            .SetAvailabilityController<ExportAvailability>()
            .SetToolTip("Export the active document to an IFC file.");
        exportButton.AddPushButton<ExportDataCommand>("DATA")
            .SetAvailabilityController<ExportAvailability>()
            .SetToolTip("Export the active document's element data to a Markdown snapshot.");

        panel.AddPushButton<AutoDimensionCommand>("Auto Dimension")
            .SetToolTip("Draw exterior and room debug lines on the active Floor Plan view.");
    }
}
