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
    private static readonly ILogger _logger = AppLoggerFactory.CreateLogger("PrintSettingsManager");

    /// <summary>Стандартные параметры качества печати (одинаковы для всех форматов).</summary>
    private static class QualityDefaults
    {
        public const bool HideScopeBoxes = true;
        public const bool ViewLinksinBlue = false;
        public const bool HideCropBoundaries = true;
        public const bool HideReforWorkPlanes = true;
        public const bool MaskCoincidentLines = false;
        public const bool HideUnreferencedViewTags = true;
        public const bool ReplaceHalftoneWithThinLines = false;

        public const MarginType MarginType = MarginType.PrinterLimit;
        public const RasterQualityType RasterQuality = RasterQualityType.High;
        public const PaperPlacementType PaperPlacement = PaperPlacementType.Margins;
        public const HiddenLineViewsType HiddenLineViews = HiddenLineViewsType.VectorProcessing;
        public const ZoomType ZoomType = ZoomType.Zoom;
        public const int Zoom = 100;
    }

    /// <summary>Устанавливает параметры печати для группы формата.</summary>
    public static void SetupPrintSetting(Document doc, SheetFormatGroup group, SysPaperSize paperSize)
    {
        PrintManager printManager = doc.PrintManager;

        // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
        PrintParameters printParameters = printSetting.PrintParameters;

        ApplyQualityParameters(printParameters);

        // Параметры формата: PaperSize, ориентация.
        printParameters.PaperSize = revitPaperSize;
        printParameters.PageOrientation = group.Orientation;

        printManager.PrintSetup.CurrentPrintSetting = printSetting;

        printManager.Apply();

        _logger.LogDebug("Print setting: {Format} {Width}x{Height} on {Printer}", group.FormatName, paperSize.Width, paperSize.Height, printManager.PrinterName);
    }

    /// <summary>Переключает PrintManager на printerName, если он ещё не выбран.</summary>
    /// <remarks>
    /// <para><b>Внимание:</b> <c>SelectNewPrintDriver</c> сбрасывает <c>InSession</c> print setting в Revit.</para>
    /// <para>Если вызывающий код опирался на <c>InSession</c> до вызова этого метода — оно пропадёт.</para>
    /// </remarks>
    public static void EnsureSelected(PrintManager printManager, string printerName)
    {
        if (printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            // Доказательство: драйвер уже выбран, раннее возвращение без смены.
            _logger.LogInformation("Print driver already selected: {Printer}", printerName);
            return;
        }

        // Перед сменой драйвера уйти с любого именованного PrintSetting, привязанного к другому
        // драйверу (например, DWF-экспортной настройки «Программа экспорта Revit DWF_...»).
        // Иначе Revit валидирует активный PrintSetting против нового драйвера и выбрасывает диалог
        // "cannot be used with ... print settings", который (при авто-подтверждении) молча сбрасывает
        // InSession — это приводит к обрезанию всех листов дефолтным форматом бумаги. InSession
        // нейтрален к драйверу, поэтому конфликт не возникает.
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

    /// <summary>Переключает CurrentPrintSetting на InSession (transient).</summary>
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

    /// <summary>Стандартные параметры качества печати (одинаковы для всех форматов).</summary>
    private static void ApplyQualityParameters(PrintParameters printParams)
    {
        printParams.Zoom = QualityDefaults.Zoom;
        printParams.ZoomType = QualityDefaults.ZoomType;
        printParams.HideScopeBoxes = QualityDefaults.HideScopeBoxes;
        printParams.ViewLinksinBlue = QualityDefaults.ViewLinksinBlue;
        printParams.HideCropBoundaries = QualityDefaults.HideCropBoundaries;
        printParams.HideReforWorkPlanes = QualityDefaults.HideReforWorkPlanes;
        printParams.MaskCoincidentLines = QualityDefaults.MaskCoincidentLines;
        printParams.HideUnreferencedViewTags = QualityDefaults.HideUnreferencedViewTags;
        printParams.ReplaceHalftoneWithThinLines = QualityDefaults.ReplaceHalftoneWithThinLines;
        printParams.MarginType = QualityDefaults.MarginType;
        printParams.RasterQuality = QualityDefaults.RasterQuality;
        printParams.PaperPlacement = QualityDefaults.PaperPlacement;
        printParams.HiddenLineViews = QualityDefaults.HiddenLineViews;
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
