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
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(PrintSettingsManager));

    /// <summary>Устанавливает параметры печати для группы формата.</summary>
    public static void SetupPrintSetting(Document doc, SheetFormatGroup group, SysPaperSize paperSize)
    {
        PrintManager printManager = doc.PrintManager;

        // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        _logger.LogDebug("Revit PaperSize matched: '{Name}'", revitPaperSize.Name);

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        // Параметры формата: PaperSize, ориентация.
        printParameters.PaperSize = revitPaperSize;
        printParameters.PageOrientation = group.Orientation;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;

        // Пользовательский формат бумаги применяется только к именованной настройке.
        string settingName = $"{group.FormatName}_{group.Orientation}";
        SaveAsNamedPrintSetting(doc, printManager, settingName);

        _logger.LogDebug("Print setting: {Format}, RevitPaperSize='{RevitPaperName}', SysPaperSize='{SysPaperName}' on {Printer}", group.FormatName, revitPaperSize.Name, paperSize.PaperName, printManager.PrinterName);
    }

    /// <summary>
    /// Сохраняет текущий InSession как именованный PrintSetting и делает его текущим.
    /// Перезаписывает существующий с тем же именем.
    /// </summary>
    private static void SaveAsNamedPrintSetting(Document doc, PrintManager printManager, string settingName)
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

        printManager.Apply();
    }

    /// <summary>
    /// Переключает PrintManager на printerName, если он ещё не выбран.
    /// </summary>
    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        if (printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            // Доказательство: драйвер уже выбран, раннее возвращение без смены.
            _logger.LogInformation("Print driver already selected: {Printer}", printerName);
            return;
        }

        // InSession исключает конфликт именованной настройки с новым драйвером.
        PrintSetup printSetup = printManager.PrintSetup;

        if (printSetup.InSession is null)
        {
            throw new InvalidOperationException("PrintSetup.InSession is null — Revit print subsystem not initialized.");
        }

        printSetup.CurrentPrintSetting = printSetup.InSession;

        printManager.SelectNewPrintDriver(printerName);

        _logger.LogInformation("Print driver switched to {Printer}", printerName);
    }

    /// <summary>Устанавливает цветность печати один раз для всего экспорта (не зависит от формата листа).</summary>
    public static void SetColorMode(Document doc, bool isColorEnabled)
    {
        PrintManager printManager = doc.PrintManager;

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        ColorDepthType colorMode = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;
        printSetting.PrintParameters.ColorDepth = colorMode;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;

        printManager.Apply();

        _logger.LogInformation("Color mode set: {Mode}", colorMode);
    }

    /// <summary>Переключает текущую настройку печати на временную.</summary>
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

    /// <summary>
    /// Стандартные параметры качества печати (одинаковы для всех форматов).
    /// </summary>
    private static void ApplyQualityParameters(PrintParameters printParams)
    {
        // Внимание: порядок важен. set_Zoom выбрасывает InvalidOperationException,
        // если ZoomType ещё не равен Zoom (по умолчанию у PDF-драйверов FitToPage).
        // Поэтому сначала задаём ZoomType, затем — само значение Zoom.
        printParams.ZoomType = ZoomType.Zoom;
        printParams.Zoom = 100;
        printParams.HideScopeBoxes = true;
        printParams.ViewLinksinBlue = false;
        printParams.HideCropBoundaries = true;
        printParams.HideReforWorkPlanes = true;
        printParams.MaskCoincidentLines = false;
        printParams.HideUnreferencedViewTags = true;
        printParams.ReplaceHalftoneWithThinLines = false;

        // Контракт Revit API: MarginType можно задать только когда PaperPlacement == Margins.
        // Поэтому PaperPlacement присваиваем первым, затем MarginType.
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
