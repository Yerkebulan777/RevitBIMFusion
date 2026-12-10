using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Commands.Dispatched;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfControl = System.Windows.Controls.Control;

namespace RevitBIMFusion.Infrastructure.Ui;

internal static class RibbonPanelBuilder
{
    private const double ButtonWidth = 85d;
    private static readonly Dictionary<object, bool> s_singleLineMenusByButton = new(ReferenceComparer.Instance);
    private static Type? s_panelViewType;
    private static bool s_buttonWidthHandlerRegistered;
    private static bool s_handlerErrorLogged;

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

#if !REVIT2019
        PulldownButton dimButton = panel.AddPullDownButton("AutoDim", "Кладочный");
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
            _ = validationButton.AddPushButton(typeof(FamilyAutoValidateSettingsCommand), "Настройки")
                .SetToolTip("Логин, пароль Family Manager и номер ПЧ.");

            _ = panel.AddPushButton(typeof(ClashReviewCommand), "Коллизии")
                .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
                .SetToolTip("Загрузить табличный HTML-отчёт Navisworks и просмотреть коллизии в Revit.");
        }

        _ = panel.AddPushButton(typeof(ElementInfoCommand), "Копировать\nID")
            .SetLargeImage("/RevitBIMFusion;component/Resources/Icons/RibbonIcon32.png")
            .SetToolTip("Скопировать в буфер обмена классы и идентификаторы выбранных элементов.");
#endif

        if (interactive)
        {
            SetButtonWidths(panel);
        }
    }

    private static void SetButtonWidths(RibbonPanel panel)
    {
        try
        {
            // Revit's push-button template measures its content even when the item model specifies Width.
            FieldInfo? itemField = typeof(RibbonItem).GetField("m_RibbonItem", BindingFlags.Instance | BindingFlags.NonPublic);
            Type? itemType = itemField?.FieldType;
            Type? buttonControlType = itemType?.Assembly.GetType("Autodesk.Windows.RibbonItemControl");
            Type? panelViewType = itemType?.Assembly.GetType("Autodesk.Private.Windows.PanelView");
            if (itemField is null || itemType is null || buttonControlType is null || panelViewType is null)
            {
                return;
            }

            PropertyInfo? resizeStyle = itemType.GetProperty("ResizeStyle");
            object? noResize = resizeStyle is { CanWrite: true, PropertyType.IsEnum: true }
                && Enum.IsDefined(resizeStyle.PropertyType, "NoResize")
                ? Enum.Parse(resizeStyle.PropertyType, "NoResize")
                : null;
            foreach (RibbonItem item in panel.GetItems())
            {
                if (itemField.GetValue(item) is { } button)
                {
                    s_singleLineMenusByButton[button] = item is PulldownButton && (item.ItemText is null || !item.ItemText.Contains("\n"));
                    if (noResize is not null)
                    {
                        resizeStyle!.SetValue(button, noResize);
                    }
                }
            }

            s_panelViewType = panelViewType;
            if (!s_buttonWidthHandlerRegistered)
            {
                // Reapply the width if Revit recreates the panel visuals when switching tabs.
                EventManager.RegisterClassHandler(buttonControlType, FrameworkElement.LoadedEvent, new RoutedEventHandler(OnRibbonItemControlLoaded));
                s_buttonWidthHandlerRegistered = true;
            }
        }
        catch (Exception ex)
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(RibbonPanelBuilder), $"Failed to adjust ribbon button widths: {ex.Message}", ex);
        }
    }

    private static void OnRibbonItemControlLoaded(object sender, RoutedEventArgs e)
    {
        if (s_panelViewType is null)
        {
            return;
        }

        try
        {
            if (sender is WpfControl { DataContext: { } button } control &&
                s_singleLineMenusByButton.TryGetValue(button, out bool singleLineMenu) &&
                VisualTreeHelper.GetParent(control) is ContentPresenter presenter &&
                s_panelViewType.IsInstanceOfType(VisualTreeHelper.GetParent(presenter)))
            {
                control.Width = ButtonWidth;

                // The native dropdown moves the arrow when the caption changes its line count.
                if (singleLineMenu && control.Template?.FindName("mDropDownButton", control) is WpfControl dropDown &&
                    dropDown.Template?.FindName("mText", dropDown) is TextBlock caption)
                {
                    caption.TextWrapping = TextWrapping.NoWrap;
                }
            }
        }
        catch (Exception ex) when (!s_handlerErrorLogged)
        {
            s_handlerErrorLogged = true;
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(RibbonPanelBuilder), $"Failed to apply ribbon button width on load: {ex.Message}", ex);
        }
        catch
        {
        }
    }

    private sealed class ReferenceComparer : IEqualityComparer<object>
    {
        public static ReferenceComparer Instance { get; } = new();

        public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

        public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
