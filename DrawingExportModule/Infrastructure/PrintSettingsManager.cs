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

    public static PrintSetting SetupPrintSetting(Document doc, PageOrientationType orientation, SysPaperSize paperSize, string printerName, bool isColorEnabled)
    {
        string colorTag = isColorEnabled ? "Color" : "Gray";
        string settingName = $"{ExportSettingPrefix}{paperSize.PaperName}-{orientation}-{colorTag}";
        ColorDepthType colorDepth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.GrayScale;
        return PrintSettingsHelper.CreateAndSelect(doc, printerName, settingName, paperSize.PaperName, orientation, colorDepth, _logger);
    }

    public static void DeleteExportSettings(Document doc) =>
        PrintSettingsHelper.DeleteSettingsWithPrefix(doc, ExportSettingPrefix, _logger);

    public static void RestoreAbandonedVirtualPrinters() => Pdf24VirtualPrinter.RestoreAbandoned(_logger);
}
