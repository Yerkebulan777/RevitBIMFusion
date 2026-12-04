using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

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

            _ = TransactionHelper.CreateTransaction(doc, "Restore print settings", () =>
            {
                PrintSetup setup = printManager.PrintSetup;
                if (_setting is PrintSetting named && named.IsValidObject)
                {
                    setup.CurrentPrintSetting = named;
                }
                else if ((setup.InSession ?? setup.CurrentPrintSetting) is IPrintSetting inSession)
                {
                    setup.CurrentPrintSetting = inSession;
                    ApplyParameters(printManager, inSession.PrintParameters);
                }

                printManager.PrintRange = _printRange;
                if (_printToFile || printManager.IsVirtual == VirtualPrinterType.None)
                {
                    printManager.PrintToFile = _printToFile;
                }
                printManager.PrintToFileName = _printToFileName;
                printManager.Apply();
            }, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(ex, "Print settings restore failed");
        }
    }


    private void ApplyParameters(PrintManager printManager, PrintParameters parameters)
    {
        if (_paperName is not null && PrintSettingsHelper.FindPaperSize(printManager, _paperName) is { } paper)
        {
            parameters.PaperSize = paper;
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
