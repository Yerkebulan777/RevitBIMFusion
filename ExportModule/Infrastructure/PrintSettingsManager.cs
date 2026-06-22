using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>Управление настройками печати InSession без сохранения в документ.</summary>
public sealed class PrintSettingsManager(ILogger<PrintSettingsManager> logger)
{
    /// <summary>Устанавливает параметры печати для группы формата.</summary>
    public bool SetupPrintSetting(Document doc, SheetFormatGroup group, SysPaperSize? paperSize)
    {
        if (paperSize is not null)
        {
            // Вынесено до try: если PrintManager недоступен — метод пусть упадёт сразу, а не маскирует исключение в catch.
            PrintManager printManager = doc.PrintManager;
            try
            {
                // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
                // PrintManager.PaperSizes содержит список, который Revit знает для текущего драйвера.
                PaperSize? revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

                if (revitPaperSize is null)
                {
                    logger.LogWarning("Revit PaperSize not found for {Format} on {Printer}", group.FormatName, printManager.PrinterName);
                    return false;
                }

                IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
                PrintParameters pp = printSetting.PrintParameters;

                ApplyQualityParameters(pp);
                ApplyFormat(pp, revitPaperSize, group.Orientation);

                printManager.PrintSetup.CurrentPrintSetting = printSetting;
                printManager.Apply();

                logger.LogInformation("Print setting applied: {Format} ({Min}x{Max}mm, {Width}x{Height} on {Printer})",
                    group.FormatName, group.MinSideMm, group.MaxSideMm, paperSize.Width, paperSize.Height, printManager.PrinterName);
                return true;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "SetupPrintSetting failed for {Format} on {Printer}", group.FormatName, printManager.PrinterName);
                return false;
            }
        }

        logger.LogWarning("No PaperSize provided for format {Format}; cannot setup print setting", group.FormatName);
        return false;
    }

    /// <summary>Устанавливает цветность печати один раз для всего экспорта (не зависит от формата листа).</summary>
    public bool SetColorMode(Document doc, bool isColorEnabled)
    {
        // Вынесено до try: если PrintManager недоступен — метод пусть упадёт сразу, а не маскирует исключение в catch.
        PrintManager printManager = doc.PrintManager;
        try
        {
            IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
            printSetting.PrintParameters.ColorDepth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;

            printManager.PrintSetup.CurrentPrintSetting = printSetting;
            printManager.Apply();

            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SetColorMode failed for {Printer}", printManager.PrinterName);
            return false;
        }
    }

    /// <summary>Сбрасывает InSession PrintSetting к драйверу принтера.</summary>
    public void RestoreDefaultSettings(Document doc, string printerName)
    {
        try
        {
            PrintManager printManager = doc.PrintManager;

            EnsurePrinterSelected(printManager, printerName);

            printManager.PrintSetup.CurrentPrintSetting = printManager.PrintSetup.InSession;

            printManager.Apply();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RestoreDefaultSettings failed for {Printer}", printerName);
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
    private static void ApplyQualityParameters(PrintParameters pp)
    {
        pp.ViewLinksinBlue = false;
        pp.HideReforWorkPlanes = true;
        pp.HideUnreferencedViewTags = true;
        pp.HideCropBoundaries = true;
        pp.HideScopeBoxes = true;
        pp.MaskCoincidentLines = false;
        pp.ReplaceHalftoneWithThinLines = false;
        pp.ZoomType = ZoomType.Zoom;
        pp.Zoom = 100;
        pp.RasterQuality = RasterQualityType.Medium;
        pp.PaperPlacement = PaperPlacementType.Margins;
        pp.MarginType = MarginType.PrinterLimit;
        pp.HiddenLineViews = HiddenLineViewsType.VectorProcessing;
    }

    /// <summary>Параметры формата: PaperSize, ориентация.</summary>
    private static void ApplyFormat(PrintParameters pp, PaperSize revitPaperSize, PageOrientationType orientation)
    {
        pp.PaperSize = revitPaperSize;
        pp.PageOrientation = orientation;
    }

    private static void EnsurePrinterSelected(PrintManager printManager, string printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName)
            && !printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printerName);
        }
    }

    private static PaperSize? FindRevitPaperSize(PrintManager printManager, string paperName)
    {
        foreach (PaperSize size in printManager.PaperSizes)
        {
            if (size.Name.Equals(paperName, StringComparison.OrdinalIgnoreCase))
            {
                return size;
            }
        }

        return null;
    }
}
