using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>Настройки печати.</summary>
public static class PrintSettingsManager
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(PrintSettingsManager));

    /// <summary>Устанавливает печать для группы.</summary>
    public static void SetupPrintSetting(Document doc, PageOrientationType orientation, SysPaperSize paperSize, string expectedPrinterName)
    {
        PrintManager printManager = doc.PrintManager;

        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        _logger.LogDebug("PaperSize: {Name}", revitPaperSize.Name);

        ConfigureInSession(printManager, revitPaperSize, orientation);

        string settingName = $"{paperSize.PaperName}-{orientation}";

        SaveAsNamedPrintSetting(doc, printManager, settingName, expectedPrinterName, () => ConfigureInSession(printManager, revitPaperSize, orientation));

        _logger.LogDebug("Print setting: {Format}, {Paper}, {Printer}", settingName, revitPaperSize.Name, printManager.PrinterName);
    }


    // Повторно применяется после printer drift.
    private static void ConfigureInSession(PrintManager printManager, PaperSize revitPaperSize, PageOrientationType orientation)
    {
        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        printParameters.PaperSize = revitPaperSize;
        printParameters.PageOrientation = orientation;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;
    }


    /// <summary>Apply с проверкой забронированного принтера.</summary>
    private static void ApplyWithInvariant(PrintManager printManager, string expectedPrinterName, Action reapplySettings)
    {
        printManager.Apply();

        if (printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _logger.LogWarning("Printer drift: {Actual} -> {Expected}", printManager.PrinterName, expectedPrinterName);

        SelectPrintDriver(printManager, expectedPrinterName);

        // SelectNewPrintDriver может сбросить PrintToFile.
        printManager.PrintToFile = true;

        // InSession тоже сбрасывается.
        reapplySettings();

        printManager.Apply();

        if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Printer invariant violated: expected '{expectedPrinterName}' but PrintManager is '{printManager.PrinterName}' "
                + "after re-select.");
        }

        _logger.LogInformation("Printer restored: {Printer}", printManager.PrinterName);
    }

    /// <summary>Сохраняет named PrintSetting.</summary>
    private static void SaveAsNamedPrintSetting(Document doc, PrintManager printManager, string settingName, string expectedPrinterName, Action configureInSession)
    {
        SaveAs(doc, printManager, settingName);

        ApplyWithInvariant(printManager, expectedPrinterName, () =>
        {
            configureInSession();
            SaveAs(doc, printManager, settingName);
        });
    }

    /// <summary>Перезаписывает named PrintSetting.</summary>
    private static void SaveAs(Document doc, PrintManager printManager, string settingName)
    {
        using Transaction t = new(doc, "RBF print setting");

        PrintSetting? existing = new FilteredElementCollector(doc)
            .OfClass(typeof(PrintSetting)).Cast<PrintSetting>()
            .FirstOrDefault(p => p.Name == settingName);

        _ = t.Start();

        if (existing is not null)
        {
            _ = doc.Delete(existing.Id);
        }

        _ = printManager.PrintSetup.SaveAs(settingName);

        _ = t.Commit();
    }

    /// <summary>Выбирает принтер.</summary>
    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        if (printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("Printer selected: {Printer}", printerName);
            return;
        }

        SelectPrintDriver(printManager, printerName);

        _logger.LogInformation("Printer switched: {Printer}", printerName);
    }

    /// <summary>Переключает драйвер через InSession.</summary>
    private static void SelectPrintDriver(PrintManager printManager, string printerName)
    {
        _ = EnsureInSessionPrintSetting(printManager);
        printManager.SelectNewPrintDriver(printerName);
    }

    /// <summary>Устанавливает цветность печати.</summary>
    public static void SetColorMode(Document doc, bool isColorEnabled, string expectedPrinterName)
    {
        PrintManager printManager = doc.PrintManager;
        ColorDepthType colorMode = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;

        // Повторно применяется после printer drift.
        void ConfigureColorMode()
        {
            IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
            printSetting.PrintParameters.ColorDepth = colorMode;
            printManager.PrintSetup.CurrentPrintSetting = printSetting;
        }

        ConfigureColorMode();

        ApplyWithInvariant(printManager, expectedPrinterName, ConfigureColorMode);

        _logger.LogInformation("Color: {Mode}, {Printer}", colorMode, printManager.PrinterName);
    }

    /// <summary>Выбирает InSession.</summary>
    private static IPrintSetting EnsureInSessionPrintSetting(PrintManager printManager)
    {
        PrintSetup printSetup = printManager.PrintSetup;

        if (printSetup.InSession is null)
        {
            throw new InvalidOperationException("PrintSetup.InSession is null — Revit print subsystem not initialized or printer not selected.");
        }

        printSetup.CurrentPrintSetting = printSetup.InSession;
        return printSetup.CurrentPrintSetting;
    }

    /// <summary>Параметры качества печати.</summary>
    private static void ApplyQualityParameters(PrintParameters printParams)
    {
        // Revit требует ZoomType перед Zoom.
        printParams.ZoomType = ZoomType.Zoom;
        printParams.Zoom = 100;
        printParams.HideScopeBoxes = true;
        printParams.ViewLinksinBlue = false;
        printParams.HideCropBoundaries = true;
        printParams.HideReforWorkPlanes = true;
        printParams.MaskCoincidentLines = false;
        printParams.HideUnreferencedViewTags = true;
        printParams.ReplaceHalftoneWithThinLines = false;

        // Revit требует PaperPlacement перед MarginType.
        printParams.PaperPlacement = PaperPlacementType.Margins;
        printParams.MarginType = MarginType.PrinterLimit;

        printParams.RasterQuality = RasterQualityType.High;
        printParams.HiddenLineViews = HiddenLineViewsType.VectorProcessing;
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
