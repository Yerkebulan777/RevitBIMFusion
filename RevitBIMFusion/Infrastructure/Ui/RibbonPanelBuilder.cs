using Autodesk.Revit.UI;
using Nice3point.Revit.Extensions.UI;
using RevitBIMFusion.Commands.Dispatched;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure.Ui;

internal static class RibbonPanelBuilder
{
    public static void Create(UIControlledApplication application, bool showClashReview)
    {
        if (application is null)
        {
            throw new ArgumentNullException(nameof(application));
        }

        RibbonPanel panel = application.CreatePanel("Commands", "RevitBIMFusion");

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

        PulldownButton dimButton = panel.AddPullDownButton("AutoDim", "AUTODIM");
        _ = dimButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");
        _ = dimButton.AddPushButton(typeof(AutoDimensionCommand), "Run")
            .SetToolTip("Полный прогон: размеры и снимки линий каждого шага. Слои сначала скрыты.");
        _ = dimButton.AddPushButton(typeof(AutoDimensionSettingsCommand), "Settings")
            .SetToolTip("Порядок, включение шагов 03, 05–10 и пороги. Cross склеивает разрывы и поглощает вложенную. Применить: изменён алгоритм — Run заново; только видимость — сразу на виде.");
        _ = dimButton.AddPushButton(typeof(AutoDimensionCopyCommand), "Copy to Floors")
            .SetToolTip("Копировать размеры на этажи: новые размеры по геометрии исходного плана. Цепочки с неоднозначной привязкой пропускаются. Существующие размеры не изменяются.");

        _ = panel.AddPushButton(typeof(ElementInfoCommand), "COPY ID")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Имя класса и Id выбранных элементов — в буфер. Пустое выделение — выбор на виде.");

        if (showClashReview)
        {
            _ = panel.AddPushButton(typeof(ClashReviewCommand), "ClashWorks")
                .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
                .SetToolTip("Загрузить табличный HTML-отчёт Navisworks и просмотреть коллизии в Revit.");
        }

        foreach (RibbonItem item in panel.GetItems())
        {
            // Revit's public ribbon API does not expose button width.
            object? internalItem = typeof(RibbonItem).GetField("m_RibbonItem", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(item);
            internalItem?.GetType().GetProperty("Width")?.SetValue(internalItem, 80d);
        }
    }
}
