using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>
/// Управление настройками печати.
/// </summary>
public static class PrintSettingsManager
{
    // Lazy: AppLoggerFactory инициализируется в AppServices.Initialize() до первого
    // обращения к процессорам экспорта, поэтому обращение через Lazy безопасно.
    // Категория задана строкой, так как статический класс нельзя использовать как generic-аргумент ILogger<T>.
    private static readonly Lazy<ILogger> _logger
        = new(() => AppLoggerFactory.CreateLogger("PrintSettingsManager"));

    /// <summary>Устанавливает параметры печати для группы формата.</summary>
    public static void SetupPrintSetting(Document doc, SheetFormatGroup group, SysPaperSize paperSize)
    {
        PrintManager printManager = doc.PrintManager;

        // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        ApplyFormat(printParameters, revitPaperSize, group.Orientation);

        printManager.PrintSetup.CurrentPrintSetting = printSetting;

        printManager.Apply();

        _logger.Value.LogDebug("Print setting: {Format} {Width}x{Height} on {Printer}", group.FormatName, paperSize.Width, paperSize.Height, printManager.PrinterName);
    }

    /// <summary>Устанавливает цветность печати один раз для всего экспорта (не зависит от формата листа).</summary>
    public static void SetColorMode(Document doc, bool isColorEnabled)
    {
        PrintManager printManager = doc.PrintManager;

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        printSetting.PrintParameters.ColorDepth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;

        printManager.Apply();
    }

    /// <summary>Переключает PrintManager на printerName, если он ещё не выбран.</summary>
    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        if (!printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printerName);
        }
    }

    /// <summary>Переключает CurrentPrintSetting на InSession (transient).</summary>
    private static IPrintSetting EnsureInSessionPrintSetting(PrintManager printManager)
    {
        PrintSetup printSetup = printManager.PrintSetup;
        printSetup.CurrentPrintSetting = printSetup.InSession;
        return printSetup.CurrentPrintSetting;
    }

    /// <summary>Стандартные параметры качества печати (одинаковы для всех форматов).</summary>
    private static void ApplyQualityParameters(PrintParameters printParams)
    {
        printParams.Zoom = 100;
        printParams.ZoomType = ZoomType.Zoom;
        printParams.HideScopeBoxes = true;
        printParams.ViewLinksinBlue = false;
        printParams.HideCropBoundaries = true;
        printParams.HideReforWorkPlanes = true;
        printParams.MaskCoincidentLines = false;
        printParams.HideUnreferencedViewTags = true;
        printParams.ReplaceHalftoneWithThinLines = false;
        printParams.MarginType = MarginType.PrinterLimit;
        printParams.RasterQuality = RasterQualityType.Medium;
        printParams.PaperPlacement = PaperPlacementType.Margins;
        printParams.HiddenLineViews = HiddenLineViewsType.VectorProcessing;
    }

    /// <summary>Параметры формата: PaperSize, ориентация.</summary>
    private static void ApplyFormat(PrintParameters printParams, PaperSize revitPaperSize, PageOrientationType orientation)
    {
        printParams.PaperSize = revitPaperSize;
        printParams.PageOrientation = orientation;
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

        throw new KeyNotFoundException($"Paper size '{paperName}' not found in current print driver.");
    }
}
