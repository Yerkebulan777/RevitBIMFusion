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

        // WHY: PulldownButton вместо SplitButton — у SplitButton лицо кнопки меняется на текст
        // последнего выбранного формата (CurrentButton), а сбросить его API не позволяет.
        PulldownButton exportButton = panel.AddPullDownButton("Export", "EXPORT");
        _ = exportButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");

        (Type Command, string Text, string ToolTip)[] exportFormats =
        [
            (typeof(ExportPdfCommand), "PDF", "Export the active document's sheets to a merged PDF file."),
            (typeof(ExportDwgCommand), "DWG", "Export the active document's sheets to DWG files."),
            (typeof(ExportNwcCommand), "NWC", "Export the active document to a Navisworks NWC file."),
            (typeof(ExportIfcCommand), "IFC", "Export the active document to an IFC file."),
            (typeof(ExportDataCommand), "DATA", "Export shared parameters (FOP) and element data of the active document."),
        ];

        foreach ((Type command, string text, string toolTip) in exportFormats)
        {
            _ = exportButton.AddPushButton(command, text)
                .SetAvailabilityController<ExportAvailability>()
                .SetToolTip(toolTip);
        }

        _ = panel.AddPushButton<AutoDimensionPerimeterCommand>("AutoDIM 1")
            .SetToolTip("Синие линии offset-контура периметра.");
        _ = panel.AddPushButton<AutoDimensionFinishCommand>("AutoDIM 2")
            .SetToolTip("Синие линии чистовой отделки после локального merge.");
        _ = panel.AddPushButton<AutoDimensionOffsetCommand>("AutoDIM 3")
            .SetToolTip("Синие линии помещений после inward-offset и дотяга.");
        _ = panel.AddPushButton<AutoDimensionMergeCommand>("AutoDIM 4")
            .SetToolTip("Линии помещений после общего merge.");
        _ = panel.AddPushButton<AutoDimensionFilterCommand>("AutoDIM 5")
            .SetToolTip("Линии помещений после hole-пар и фильтра, включая отсев по длине.");
        _ = panel.AddPushButton<AutoDimensionCommand>("AutoDIM 6")
            .SetToolTip("Полный прогон: Id и размеры на активном Floor Plan.");
    }
}
