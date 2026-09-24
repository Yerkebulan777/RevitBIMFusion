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

        // Тот же вид, что у EXPORT: прогон, слои шагов 01–13, видимость и окно настроек.
        PulldownButton dimButton = panel.AddPullDownButton("AutoDim", "AUTODIM");
        _ = dimButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");

        (Type Command, string Text, string ToolTip)[][] dimGroups =
        [
            [
                (typeof(AutoDimensionCommand), "Run", "Полный прогон: размеры и снимки линий каждого шага. Слои сначала скрыты."),
            ],
            [
                (typeof(DimContourVisibilityCommand), "01 Contour", "Наружная грань периметра до отступа 1000 мм."),
                (typeof(DimPerimVisibilityCommand), "02 Perim", "Периметр после отступа 1000 мм."),
                (typeof(DimFinishVisibilityCommand), "03 Finish", "Грань чистовой отделки."),
                (typeof(DimGapVisibilityCommand), "04 Gap", "Закрытие коллинеарного разрыва."),
                (typeof(DimRoomMergeVisibilityCommand), "05 Merge", "Склейка внутри комнаты."),
                (typeof(DimOffsetVisibilityCommand), "06 Offset", "Сдвиг линии внутрь."),
                (typeof(DimCrossMergeVisibilityCommand), "07 Cross", "Склейка между комнатами до отсева по весу."),
                (typeof(DimWeightVisibilityCommand), "08 Weight", "Отсев коротких по весу уже склеенной линии."),
                (typeof(DimNestedVisibilityCommand), "09 Nested", "Фильтр 6.1: поглощение до дотяга концов."),
                (typeof(DimExtendVisibilityCommand), "10 Extend", "Дотяг концов после Nested."),
                (typeof(DimHolesVisibilityCommand), "11 Holes", "Фильтр 6.2: пары отверстий."),
                (typeof(DimSharedVisibilityCommand), "12 Shared", "Фильтр 6.3: дубли."),
                (typeof(DimExtraVisibilityCommand), "13 Extra", "Фильтр 6.4: лишние линии малой комнаты."),
            ],
            [
                (typeof(DimDimensionsVisibilityCommand), "14 Dims", "Категория «Размеры» и прямоугольники эталона текста."),
                (typeof(DimOnlyDimensionsCommand), "Rooms", "Включить или выключить категорию «Помещения» и все её подкатегории."),
            ],
            [
                (typeof(AutoDimensionSettingsCommand), "Settings", "Порядок, включение шагов 04–13 и пороги. Применить: изменён алгоритм — Run заново; только видимость — сразу на виде."),
            ],
        ];

        for (int group = 0; group < dimGroups.Length; group++)
        {
            if (group > 0)
            {
                dimButton.AddSeparator();
            }

            foreach ((Type command, string text, string toolTip) in dimGroups[group])
            {
                _ = dimButton.AddPushButton(command, text).SetToolTip(toolTip);
            }
        }
    }
}
