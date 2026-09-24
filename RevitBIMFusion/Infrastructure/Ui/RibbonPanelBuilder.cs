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

        _ = panel.AddPushButton<AutoDimensionCommand>("AUTODIM")
            .SetToolTip("Полный прогон: размеры и снимки линий каждого шага. Слои сначала скрыты.");

        (Type Command, string Text, string ToolTip)[] toggles =
        [
            (typeof(DimContourVisibilityCommand), "01\nContour", "Наружная грань периметра до отступа 1000 мм."),
            (typeof(DimPerimVisibilityCommand), "02\nPerim", "Периметр после отступа 1000 мм."),
            (typeof(DimFinishVisibilityCommand), "03\nFinish", "Грань чистовой отделки."),
            (typeof(DimGapVisibilityCommand), "04\nGap", "Закрытие коллинеарного разрыва."),
            (typeof(DimRoomMergeVisibilityCommand), "05\nMerge", "Склейка внутри комнаты."),
            (typeof(DimOffsetVisibilityCommand), "06\nOffset", "Сдвиг линии внутрь."),
            (typeof(DimCrossMergeVisibilityCommand), "07\nCross", "Склейка между комнатами до отсева по весу."),
            (typeof(DimWeightVisibilityCommand), "08\nWeight", "Отсев коротких по весу уже склеенной линии."),
            (typeof(DimNestedVisibilityCommand), "09\nNested", "Фильтр 6.1: поглощение до дотяга концов."),
            (typeof(DimExtendVisibilityCommand), "10\nExtend", "Дотяг концов после Nested."),
            (typeof(DimHolesVisibilityCommand), "11\nHoles", "Фильтр 6.2: пары отверстий."),
            (typeof(DimSharedVisibilityCommand), "12\nShared", "Фильтр 6.3: дубли."),
            (typeof(DimExtraVisibilityCommand), "13\nExtra", "Фильтр 6.4: лишние линии малой комнаты."),
            (typeof(DimDimensionsVisibilityCommand), "14\nDims", "Категория «Размеры» и прямоугольники эталона текста."),
            (typeof(DimOnlyDimensionsCommand), "Lines\nRooms", "Скрыть на виде категорию «Линии» и переключить помещения со всеми подкатегориями."),
        ];

        string assembly = typeof(AutoDimensionCommand).Assembly.Location;
        for (int index = 0; index < toggles.Length;)
        {
            int left = toggles.Length - index;
            if (left >= 3)
            {
                SetTips(panel.AddStackedItems(Button(toggles[index], assembly), Button(toggles[index + 1], assembly), Button(toggles[index + 2], assembly)), toggles, index);
                index += 3;
            }
            else
            {
                SetTips(panel.AddStackedItems(Button(toggles[index], assembly), Button(toggles[index + 1], assembly)), toggles, index);
                index += 2;
            }
        }
    }

    private static PushButtonData Button((Type Command, string Text, string ToolTip) item, string assembly)
        => new(item.Command.Name, item.Text, assembly, item.Command.FullName!);

    private static void SetTips(
        IList<RibbonItem> items,
        (Type Command, string Text, string ToolTip)[] toggles,
        int start)
    {
        for (int index = 0; index < items.Count; index++)
        {
            items[index].ToolTip = toggles[start + index].ToolTip;
        }
    }
}
