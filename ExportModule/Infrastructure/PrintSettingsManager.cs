using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>
/// Управление настройками печати InSession без сохранения в документ.
/// </summary>
public sealed class PrintSettingsManager(ILogger<PrintSettingsManager> logger)
{
    /// <summary>Устанавливает параметры печати для группы формата.</summary>
    public void SetupPrintSetting(Document doc, SheetFormatGroup group, SysPaperSize? paperSize)
    {
        if (paperSize is null)
        {
            throw new InvalidOperationException(
                $"No PaperSize provided for format '{group.FormatName}'. Cannot setup print setting. "
                + "PaperSizeManager must create the driver paper size before SetupPrintSetting is called.");
        }

        // Прямой доступ к PrintManager: если Revit API не может его вернуть, исключение пробрасывается
        // через WorkerCommandHandler в ResultFile, и Telegram-бот видит структурированную ошибку.
        PrintManager printManager = doc.PrintManager;

        // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
        // PrintManager.PaperSizes содержит список, который Revit знает для текущего драйвера.
        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters pp = printSetting.PrintParameters;

        ApplyQualityParameters(pp);
        ApplyFormat(pp, revitPaperSize, group.Orientation);

        printManager.PrintSetup.CurrentPrintSetting = printSetting;
        printManager.Apply();

        logger.LogInformation(
            "Print setting applied: {Format} ({Width}x{Height}) on {Printer}",
            group.FormatName, paperSize.Width, paperSize.Height, printManager.PrinterName);
    }

    /// <summary>Устанавливает цветность печати один раз для всего экспорта (не зависит от формата листа).</summary>
    public void SetColorMode(Document doc, bool isColorEnabled)
    {
        PrintManager printManager = doc.PrintManager;

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        printSetting.PrintParameters.ColorDepth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;
        printManager.Apply();
    }

    /// <summary>Сбрасывает InSession PrintSetting к драйверу принтера.</summary>
    public void RestoreDefaultSettings(Document doc, string printerName)
    {
        PrintManager printManager = doc.PrintManager;

        PrintDriverSelector.EnsureSelected(printManager, printerName);

        printManager.PrintSetup.CurrentPrintSetting = printManager.PrintSetup.InSession;

        printManager.Apply();
    }

    /// <summary>Переключает CurrentPrintSetting на InSession (transient).</summary>
    private static IPrintSetting EnsureInSessionPrintSetting(PrintManager printManager)
    {
        PrintSetup printSetup = printManager.PrintSetup;
        printSetup.CurrentPrintSetting = printSetup.InSession;
        return printSetup.CurrentPrintSetting;
    }

    /// <summary>Стандартные параметры качества печати (одинаковы для всех форматов).</summary>
    private static void ApplyQualityParameters(PrintParameters pp)
    {
        pp.Zoom = 100;
        pp.ZoomType = ZoomType.Zoom;
        pp.HideScopeBoxes = true; // Скрываем ScopeBox.
        pp.ViewLinksinBlue = false; // Не печатаем ссылки на виды в синем цвете.
        pp.HideCropBoundaries = true; // Скрываем границы обрезки на листе.
        pp.HideReforWorkPlanes = true; // Скрываем границы рабочих плоскостей на листе.
        pp.MaskCoincidentLines = false; // Не маскируем совпадающие линии на листе.
        pp.HideUnreferencedViewTags = true; // Скрываем непомеченные теги видов на листе.
        pp.ReplaceHalftoneWithThinLines = false; // Не заменяем полутоновые линии на тонкие.
        pp.MarginType = MarginType.PrinterLimit;  // Используем ограничения драйвера принтера.
        pp.RasterQuality = RasterQualityType.Medium; // Среднее качество растрового изображения.
        pp.PaperPlacement = PaperPlacementType.Margins; // Размещение бумаги по полям.
        pp.HiddenLineViews = HiddenLineViewsType.VectorProcessing; // Векторная обработка скрытых линий.
    }

    /// <summary>Параметры формата: PaperSize, ориентация.</summary>
    private static void ApplyFormat(PrintParameters pp, PaperSize revitPaperSize, PageOrientationType orientation)
    {
        pp.PaperSize = revitPaperSize;
        pp.PageOrientation = orientation;
    }


    private static PaperSize FindRevitPaperSize(PrintManager printManager, string paperName)
    {
        foreach (PaperSize size in printManager.PaperSizes)
        {
            if (size.Name.Equals(paperName, StringComparison.OrdinalIgnoreCase))
            {
                return size;
            }
        }

        throw new NotImplementedException($"Paper size '{paperName}' not found.");
    }
}
