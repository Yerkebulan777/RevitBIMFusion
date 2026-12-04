using Autodesk.Revit.DB;
using CommonUtils.Logging;
using DrawingExportModule.Infrastructure.Printers;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace DrawingExportModule.Infrastructure;

public static class PrintSettingsManager
{
    private const string ExportSettingPrefix = "RBF ";

    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(PrintSettingsManager));

    public static PrintSetting SetupPrintSetting(Document doc, PageOrientationType orientation, SysPaperSize paperSize, string expectedPrinterName, bool isColorEnabled)
    {
        PrintManager printManager = doc.PrintManager;

        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);
        string colorTag = isColorEnabled ? "Color" : "Gray";
        string settingName = $"{ExportSettingPrefix}{paperSize.PaperName}-{orientation}-{colorTag}";

        ConfigureInSession(printManager, revitPaperSize, orientation, isColorEnabled);

        SaveAsNamedPrintSetting(doc, printManager, settingName, expectedPrinterName, () => ConfigureInSession(printManager, revitPaperSize, orientation, isColorEnabled));

        _logger.LogDebug("Print setting: {Format}, {Paper}, {Printer}", settingName, revitPaperSize.Name, printManager.PrinterName);
        return printManager.PrintSetup.CurrentPrintSetting as PrintSetting
            ?? throw new InvalidOperationException($"Named print setting {settingName} was not selected");
    }

    public static void SelectPrintSetting(Document doc, PrintSetting setting, string printerName)
    {
        PrintManager manager = doc.PrintManager;
        void Select() => manager.PrintSetup.CurrentPrintSetting = setting;

        Select();
        ApplyWithInvariant(doc, manager, printerName, Select);
    }


    public static void RestoreAbandonedVirtualPrinters() => Pdf24VirtualPrinter.RestoreAbandoned(_logger);


    public static void DeleteExportSettings(Document doc)
    {
        try
        {
            List<ElementId> ids = [];
            using FilteredElementCollector collector = new(doc);
            foreach (Element element in collector.OfClass(typeof(PrintSetting)))
            {
                if (element is PrintSetting setting && setting.Name.StartsWith(ExportSettingPrefix, StringComparison.Ordinal))
                {
                    ids.Add(setting.Id);
                }
            }

            if (ids.Count > 0)
            {
                _ = TransactionHelper.CreateTransaction(doc, "Remove RBF print settings", () => doc.Delete(ids), _logger);
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "RBF print settings cleanup failed");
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
        PrintSetting? existing = null;
        using (FilteredElementCollector collector = new(doc))
        {
            foreach (Element element in collector.OfClass(typeof(PrintSetting)))
            {
                if (element is PrintSetting candidate && string.Equals(candidate.Name, settingName, StringComparison.Ordinal))
                {
                    existing = candidate;
                    break;
                }
            }
        }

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


    private static void ConfigureInSession(PrintManager printManager, PaperSize revitPaperSize, PageOrientationType orientation, bool isColorEnabled)
    {
        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        printParameters.PaperSize = revitPaperSize;
        printParameters.PageOrientation = orientation;
        printParameters.ColorDepth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.GrayScale;

        printManager.PrintRange = PrintRange.Current;
        printManager.PrintSetup.CurrentPrintSetting = printSetting;
    }


    private static void ApplyWithInvariant(Document doc, PrintManager printManager, string expectedPrinterName, Action reapplySettings)
    {
        if (!TransactionHelper.CreateTransaction(doc, "Apply print settings", printManager.Apply))
        {
            throw new InvalidOperationException("Applying print settings failed");
        }

        if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Printer drift: {Actual} -> {Expected}", printManager.PrinterName, expectedPrinterName);

            _ = EnsureInSessionPrintSetting(printManager);
            printManager.SelectNewPrintDriver(expectedPrinterName);

            printManager.PrintToFile = true;

            reapplySettings();

            if (!TransactionHelper.CreateTransaction(doc, "Apply print settings after driver switch", printManager.Apply))
            {
                throw new InvalidOperationException("Applying print settings after driver switch failed");
            }

            if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Printer invariant violated: expected {expectedPrinterName} but PrintManager is {printManager.PrinterName}");
            }

            _logger.LogInformation("Printer restored: {Printer}", printManager.PrinterName);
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

public sealed class PrintManagerState
{
    private readonly string _printerName;
    private readonly bool _printToFile;
    private readonly string _printToFileName;
    private readonly PrintRange _printRange;
    private readonly IPrintSetting? _setting;
    private readonly string? _paperName;
    private readonly PageOrientationType? _pageOrientation;
    private readonly ColorDepthType? _colorDepth;

    private PrintManagerState(PrintManager printManager)
    {
        _printerName = printManager.PrinterName;
        _printToFile = printManager.PrintToFile;
        _printToFileName = printManager.PrintToFileName;
        _printRange = printManager.PrintRange;
        _setting = printManager.PrintSetup.CurrentPrintSetting ?? printManager.PrintSetup.InSession;

        PrintParameters? parameters = _setting?.PrintParameters;
        if (parameters is not null)
        {
            _paperName = parameters.PaperSize?.Name;
            _pageOrientation = parameters.PageOrientation;
            _colorDepth = parameters.ColorDepth;
        }
    }

    public static PrintManagerState? TryCapture(Document doc, ILogger logger)
    {
        try
        {
            return new PrintManagerState(doc.PrintManager);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Print settings capture failed");
            return null;
        }
    }

    public void Restore(Document doc, ILogger logger)
    {
        try
        {
            PrintManager printManager = doc.PrintManager;

            if (!string.Equals(printManager.PrinterName, _printerName, StringComparison.OrdinalIgnoreCase))
            {
                printManager.SelectNewPrintDriver(_printerName);
            }

            PrintSetup setup = printManager.PrintSetup;
            if (_setting is PrintSetting named && named.IsValidObject)
            {
                setup.CurrentPrintSetting = named;
            }
            else if ((setup.InSession ?? setup.CurrentPrintSetting) is IPrintSetting inSession)
            {
                // The in-session setting is the object the export mutated; reapply the captured values.
                setup.CurrentPrintSetting = inSession;
                ApplyParameters(printManager, inSession.PrintParameters);
            }

            printManager.PrintRange = _printRange;
            printManager.PrintToFile = _printToFile;
            printManager.PrintToFileName = _printToFileName;

            _ = TransactionHelper.CreateTransaction(doc, "Restore print settings", printManager.Apply, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Print settings restore failed");
        }
    }


    private void ApplyParameters(PrintManager printManager, PrintParameters parameters)
    {
        if (_paperName is not null)
        {
            foreach (PaperSize paper in printManager.PaperSizes)
            {
                if (paper.Name.Equals(_paperName, StringComparison.OrdinalIgnoreCase))
                {
                    parameters.PaperSize = paper;
                    break;
                }
            }
        }

        if (_pageOrientation is PageOrientationType orientation)
        {
            parameters.PageOrientation = orientation;
        }

        if (_colorDepth is ColorDepthType colorDepth)
        {
            parameters.ColorDepth = colorDepth;
        }
    }
}
