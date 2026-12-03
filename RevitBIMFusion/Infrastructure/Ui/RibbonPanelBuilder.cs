using Autodesk.Revit.UI;
using Nice3point.Revit.Extensions.UI;
using RevitBIMFusion.Commands.Dispatched;
using System.Reflection;

namespace RevitBIMFusion.Infrastructure.Ui;

internal static class RibbonPanelBuilder
{
    public static void Create(UIControlledApplication application, bool interactive)
    {
        if (application is null)
        {
            throw new ArgumentNullException(nameof(application));
        }

        RibbonPanel panel = application.CreatePanel("Команды", "RevitBIMFusion");

        PulldownButton exportButton = panel.AddPullDownButton("Export", "Экспорт");
        _ = exportButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");

        (Type Command, string Text, string ToolTip)[] exportFormats =
        [
            (typeof(ExportPdfCommand), "PDF", "Объединить листы текущего проекта в один файл PDF."),
            (typeof(ExportDwgCommand), "DWG", "Экспортировать листы текущего проекта в файлы DWG."),
            (typeof(ExportNwcCommand), "NWC", "Экспортировать текущий проект в файл NWC для Navisworks."),
            (typeof(ExportIfcCommand), "IFC", "Экспортировать текущий проект в файл IFC."),
            (typeof(ExportDataCommand), "Данные", "Экспортировать общие параметры и данные элементов текущего проекта."),
        ];

        foreach ((Type command, string text, string toolTip) in exportFormats)
        {
            _ = exportButton.AddPushButton(command, text)
                .SetAvailabilityController<ExportAvailability>()
                .SetToolTip(toolTip);
        }

        PulldownButton dimButton = panel.AddPullDownButton("AutoDim", "Размеры");
        _ = dimButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");
        _ = dimButton.AddPushButton(typeof(AutoDimensionCommand), "Построить")
            .SetToolTip("Построить размеры на активном плане этажа.");
        _ = dimButton.AddPushButton(typeof(AutoDimensionSettingsCommand), "Настройки")
            .SetToolTip("Настроить типы размеров, этапы построения и видимость диагностических линий.");
        _ = dimButton.AddPushButton(typeof(AutoDimensionCopyCommand), "Копировать на этажи")
            .SetToolTip("Копировать размеры с активного плана на планы других этажей.");

        if (interactive)
        {
            PulldownButton validationButton = panel.AddPullDownButton("FamilyValidation", "Валидация\nсемейств");
            _ = validationButton.SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png");
            _ = validationButton.AddPushButton(typeof(FamilyAutoValidateCommand), "Проверить модель")
                .SetAvailabilityController<FamilyValidationAvailability>()
                .SetToolTip("Проверить семейства и системные типоразмеры текущей модели в базе Family Manager и сохранить Excel-отчёт.");
            _ = validationButton.AddPushButton(typeof(FamilyAutoValidateFolderCommand), "Проверить папку…")
                .SetToolTip("Проверить все модели .rvt в выбранной папке; отчёт у каждой модели, сводка и лог — в корне папки.");
            _ = validationButton.AddPushButton(typeof(FamilyAutoValidateSettingsCommand), "Настройки")
                .SetToolTip("Логин, пароль Family Manager и номер ПЧ.");

            _ = panel.AddPushButton(typeof(ClashReviewCommand), "Коллизии")
                .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
                .SetToolTip("Загрузить табличный HTML-отчёт Navisworks и просмотреть коллизии в Revit.");
        }

        _ = panel.AddPushButton(typeof(ElementInfoCommand), "Копировать\nID")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Скопировать в буфер обмена классы и идентификаторы выбранных элементов.");

        foreach (RibbonItem item in panel.GetItems())
        {
            // Revit's public ribbon API does not expose button width.
            object? internalItem = typeof(RibbonItem).GetField("m_RibbonItem", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(item);
            internalItem?.GetType().GetProperty("Width")?.SetValue(internalItem, 80d);
        }
    }
}
