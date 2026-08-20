using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>Настройки печати.</summary>
public static class PrintSettingsManager
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(PrintSettingsManager));

    /// <summary>
    /// Устанавливает печать для группы.
    /// </summary>
    public static void SetupPrintSetting(Document doc, PageOrientationType orientation, SysPaperSize paperSize, string expectedPrinterName, bool isColorEnabled)
    {
        PrintManager printManager = doc.PrintManager;

        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        ConfigureInSession(printManager, revitPaperSize, orientation, isColorEnabled);

        string settingName = $"{paperSize.PaperName}-{orientation}";

        SaveAsNamedPrintSetting(doc, printManager, settingName, expectedPrinterName, () => ConfigureInSession(printManager, revitPaperSize, orientation, isColorEnabled));

        _logger.LogDebug("Print setting: {Format}, {Paper}, {Printer}", settingName, revitPaperSize.Name, printManager.PrinterName);
    }


    // Повторно применяется после printer drift.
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


    /// <summary>Apply с проверкой забронированного принтера.
    /// PrintManager.Apply() может фиксировать настройки печати в документе — требует открытой транзакции,
    /// иначе следующий doc.Regenerate() падает с "Modification of the document is forbidden".</summary>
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


    /// <summary>Сохраняет named PrintSetting.</summary>
    private static void SaveAsNamedPrintSetting(Document doc, PrintManager printManager, string settingName, string expectedPrinterName, Action configureInSession)
    {
        SaveAs(doc, printManager, settingName);

        ApplyWithInvariant(doc, printManager, expectedPrinterName, () =>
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

    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        // WHY: always rebind. If the acquired queue is already PrintManager's printer
        // (Windows default), skipping SelectNewPrintDriver leaves a stale driver session:
        // SubmitPrint returns true, PDF24 writes nothing, temp stays empty until timeout.
        _ = EnsureInSessionPrintSetting(printManager);
        printManager.SelectNewPrintDriver(printerName);

        _logger.LogInformation("Printer switched: {Printer}", printerName);
    }

    /// <summary>
    /// Устанавливает на временные сессионные настройки (PrintSetup.InSession).
    /// </summary>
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

    // Revit requires PaperPlacement, ZoomType, etc. before their dependent params.
    private static void ApplyQualityParameters(PrintParameters printParams)
    {
#if REVIT2025 || REVIT2026
        // Revit API: PaperPlacementType.Margins устарел (2026) — используйте LowerLeft.
        printParams.PaperPlacement = PaperPlacementType.LowerLeft;
#else
        printParams.PaperPlacement = PaperPlacementType.Margins;
#endif
        printParams.MarginType = MarginType.PrinterLimit;

        // Revit API: ZoomType перед Zoom. Масштаб печати всегда 100%; fit — ViewHelper.TryOpenZoomAndRefreshSheet.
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
