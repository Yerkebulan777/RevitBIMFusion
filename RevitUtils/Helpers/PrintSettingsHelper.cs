using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class PrintSettingsHelper
{
    public static PrintSetting CreateAndSelect(
        Document doc, string printerName, string settingName, string paperName,
        PageOrientationType orientation, ColorDepthType colorDepth, ILogger logger)
    {
        PrintManager printManager = doc.PrintManager;
        PaperSize revitPaperSize = FindPaperSize(printManager, paperName)
            ?? throw new KeyNotFoundException($"Paper size '{paperName}' not found in current print driver.");

        PrintSetting SaveSetting()
        {
            ConfigureInSession(printManager, revitPaperSize, orientation, colorDepth);
            SaveAs(doc, printManager, settingName);
            return FindPrintSetting(doc, settingName)
                ?? throw new InvalidOperationException($"Saved print setting {settingName} was not found");
        }

        PrintSetting setting = ApplyWithInvariant(doc, printManager, printerName, SaveSetting, logger);

        logger.LogDebug("Print setting: {Format}, {Paper}, {Printer}", settingName, revitPaperSize.Name, printManager.PrinterName);
        return setting;
    }

    public static void SelectSetting(Document doc, PrintSetting setting, string printerName, ILogger logger)
    {
        _ = ApplyWithInvariant(doc, doc.PrintManager, printerName, () => setting, logger);
    }


    public static void DeleteSettingsWithPrefix(Document doc, string namePrefix, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(namePrefix))
        {
            throw new ArgumentException("A print setting prefix is required.", nameof(namePrefix));
        }

        try
        {
            List<ElementId> ids = [];
            using FilteredElementCollector collector = new(doc);
            foreach (Element element in collector.OfClass(typeof(PrintSetting)))
            {
                if (element is PrintSetting setting && setting.Name.StartsWith(namePrefix, StringComparison.Ordinal))
                {
                    ids.Add(setting.Id);
                }
            }

            if (ids.Count > 0)
            {
                _ = TransactionHelper.CreateTransaction(doc, $"Remove {namePrefix}print settings", () => doc.Delete(ids), logger);
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Print settings cleanup failed for prefix {Prefix}", namePrefix);
        }
    }


    private static PrintSetting? FindPrintSetting(Document doc, string settingName)
    {
        using FilteredElementCollector collector = new(doc);
        return collector.OfClass(typeof(PrintSetting)).Cast<PrintSetting>()
            .FirstOrDefault(setting => string.Equals(setting.Name, settingName, StringComparison.Ordinal));
    }


    private static void SaveAs(Document doc, PrintManager printManager, string settingName)
    {
        PrintSetting? existing = FindPrintSetting(doc, settingName);

        if (!TransactionHelper.CreateTransaction(doc, "RBF print setting", () =>
        {
            if (existing is not null)
            {
                _ = doc.Delete(existing.Id);
            }

            if (!printManager.PrintSetup.SaveAs(settingName))
            {
                throw new InvalidOperationException($"Could not save print setting {settingName}");
            }
        }))
        {
            throw new InvalidOperationException("RBF print setting transaction did not complete");
        }
    }


    private static void ConfigureInSession(PrintManager printManager, PaperSize revitPaperSize, PageOrientationType orientation, ColorDepthType colorDepth)
    {
        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        printParameters.PaperSize = revitPaperSize;
        printParameters.PageOrientation = orientation;
        printParameters.ColorDepth = colorDepth;

        printManager.PrintRange = PrintRange.Current;
        printManager.PrintSetup.CurrentPrintSetting = printSetting;
    }


    private static PrintSetting ApplyWithInvariant(Document doc, PrintManager printManager, string expectedPrinterName, Func<PrintSetting> getSetting, ILogger logger)
    {
        PrintSetting SelectAndApply()
        {
            PrintSetting setting = getSetting();
            return TransactionHelper.CreateTransaction(doc, "Apply print settings", () =>
            {
                printManager.PrintSetup.CurrentPrintSetting = setting;
                printManager.Apply();
                return setting;
            }, logger);
        }

        PrintSetting applied = SelectAndApply();
        if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Printer drift: {Actual} -> {Expected}", printManager.PrinterName, expectedPrinterName);

            _ = EnsureInSessionPrintSetting(printManager);
            printManager.SelectNewPrintDriver(expectedPrinterName);

            printManager.PrintToFile = true;

            applied = SelectAndApply();

            if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Printer invariant violated: expected {expectedPrinterName} but PrintManager is {printManager.PrinterName}");
            }

            logger.LogInformation("Printer restored: {Printer}", printManager.PrinterName);
        }

        return applied;
    }


    public static void SelectPrinterForFile(Document doc, string printerName, ILogger logger)
    {
        PrintManager printManager = doc.PrintManager;
        _ = EnsureInSessionPrintSetting(printManager);
        printManager.SelectNewPrintDriver(printerName);

        logger.LogInformation("Printer switched: {Printer}", printerName);
        printManager.PrintToFile = true;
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

    internal static PaperSize? FindPaperSize(PrintManager printManager, string paperName)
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
