using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace DrawingExportModule.Infrastructure;

public static class PrintSettingsManager
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(PrintSettingsManager));

    public static void SetupPrintSetting(Document doc, PageOrientationType orientation, SysPaperSize paperSize, string expectedPrinterName, bool isColorEnabled)
    {
        PrintManager printManager = doc.PrintManager;

        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        ConfigureInSession(printManager, revitPaperSize, orientation, isColorEnabled);

        string settingName = $"{paperSize.PaperName}-{orientation}";

        SaveAsNamedPrintSetting(doc, printManager, settingName, expectedPrinterName, () => ConfigureInSession(printManager, revitPaperSize, orientation, isColorEnabled));

        _logger.LogDebug("Print setting: {Format}, {Paper}, {Printer}", settingName, revitPaperSize.Name, printManager.PrinterName);
    }


    private static void ConfigureInSession(PrintManager printManager, PaperSize revitPaperSize, PageOrientationType orientation, bool isColorEnabled)
    {
        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        printParameters.PaperSize = revitPaperSize;
        printParameters.PageOrientation = orientation;
        printParameters.ColorDepth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;

        printManager.PrintRange = PrintRange.Current;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;
    }


    private static void ApplyWithInvariant(Document doc, PrintManager printManager, string expectedPrinterName, Action reapplySettings)
    {
        _ = TransactionHelper.CreateTransaction(doc, "Apply print settings", printManager.Apply);

        if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Printer drift: {Actual} -> {Expected}", printManager.PrinterName, expectedPrinterName);

            _ = EnsureInSessionPrintSetting(printManager);
            printManager.SelectNewPrintDriver(expectedPrinterName);

            printManager.PrintToFile = true;

            reapplySettings();

            _ = TransactionHelper.CreateTransaction(doc, "Apply print settings after driver switch", printManager.Apply);

            if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Printer invariant violated: expected {expectedPrinterName} but PrintManager is {printManager.PrinterName}");
            }

            _logger.LogInformation("Printer restored: {Printer}", printManager.PrinterName);
        }
    }


    private static void SaveAsNamedPrintSetting(Document doc, PrintManager printManager, string settingName, string expectedPrinterName, Action configureInSession)
    {
        SaveAs(doc, printManager, settingName);

        ApplyWithInvariant(doc, printManager, expectedPrinterName, () =>
        {
            configureInSession();
            SaveAs(doc, printManager, settingName);
        });
    }


    private static void SaveAs(Document doc, PrintManager printManager, string settingName)
    {
        PrintSetting? existing = new FilteredElementCollector(doc)
            .OfClass(typeof(PrintSetting)).Cast<PrintSetting>()
            .FirstOrDefault(p => p.Name == settingName);

        if (!TransactionHelper.CreateTransaction(doc, "RBF print setting", () =>
        {
            if (existing is not null)
            {
                _ = doc.Delete(existing.Id);
            }

            _ = printManager.PrintSetup.SaveAs(settingName);
        }))
        {
            throw new InvalidOperationException("RBF print setting transaction did not complete");
        }
    }

    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        _ = EnsureInSessionPrintSetting(printManager);
        printManager.SelectNewPrintDriver(printerName);

        _logger.LogInformation("Printer switched: {Printer}", printerName);
    }

    private static IPrintSetting EnsureInSessionPrintSetting(PrintManager printManager)
    {
        PrintSetup printSetup = printManager.PrintSetup;

        if (printSetup.InSession is null)
        {
            printManager.SelectNewPrintDriver(printManager.PrinterName);
        }

        if (printSetup.InSession is not null)
        {
            printSetup.CurrentPrintSetting = printSetup.InSession;
            return printSetup.CurrentPrintSetting;
        }

        throw new InvalidOperationException("Cannot initialize Revit print subsystem. Ensure a printer is installed and selected.");
    }

    private static void ApplyQualityParameters(PrintParameters printParams)
    {
#if REVIT2025 || REVIT2026
        printParams.PaperPlacement = PaperPlacementType.LowerLeft;
#else
        printParams.PaperPlacement = PaperPlacementType.Margins;
#endif
        printParams.MarginType = MarginType.PrinterLimit;

        printParams.ZoomType = ZoomType.Zoom;
        printParams.Zoom = 100;

        printParams.HideScopeBoxes = true;
        printParams.ViewLinksinBlue = false;
        printParams.HideCropBoundaries = true;
        printParams.HideReforWorkPlanes = true;
        printParams.MaskCoincidentLines = false;
        printParams.HideUnreferencedViewTags = true;
        printParams.ReplaceHalftoneWithThinLines = false;

        printParams.RasterQuality = RasterQualityType.Medium;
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
