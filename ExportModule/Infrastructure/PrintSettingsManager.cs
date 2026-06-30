using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using SysPaperSize = System.Drawing.Printing.PaperSize;
using SysPrinterSettings = System.Drawing.Printing.PrinterSettings;

namespace ExportModule.Infrastructure;

/// <summary>
/// Управление настройками печати.
/// </summary>
public static class PrintSettingsManager
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger<LoggerCategory>();

    // TODO: убрать после диагностики paper-size бага (PDF24 печатает Letter вместо запрошенного формата).
    // true = именованный PrintSetting (тест), false = откат на InSession (см. AGENTS.md).
    private static readonly bool UseNamedPrintSettingDiagnostic = true;

    private sealed class LoggerCategory
    {
    }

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

        if (UseNamedPrintSettingDiagnostic)
        {
            // ВРЕМЕННО (диагностика): именованный PrintSetting вместо InSession — проверка гипотезы,
            // что Revit не применяет PaperSize к InSession для нестандартных форм PDF24 и тихо
            // печатает в дефолтный формат очереди. AGENTS.md документирует InSession как осознанный
            // выбор (именованные настройки засоряют модель) — это не постоянная замена, только тест.
            string diagSettingName = $"RBF_DIAG_{group.FormatName}_{group.Orientation}";
            SaveAsNamedPrintSetting(doc, printManager, diagSettingName);
        }
        else
        {
            printManager.Apply();
        }

        LogDriverDefaultPaperSize(printManager.PrinterName, group.FormatName, group.Orientation);

        _logger.LogDebug("Print setting: {Format} {Orientation}, RevitPaperSize='{RevitPaperName}', SysPaperSize='{SysPaperName}' {WidthIn100In}x{HeightIn100In} (1/100in) on {Printer}",
            group.FormatName, group.Orientation, revitPaperSize.Name, paperSize.PaperName, paperSize.Width, paperSize.Height, printManager.PrinterName);
    }

    /// <summary>Сохраняет текущий InSession как именованный PrintSetting и делает его текущим. Перезаписывает существующий с тем же именем.</summary>
    private static void SaveAsNamedPrintSetting(Document doc, PrintManager printManager, string settingName)
    {
        using Transaction t = new(doc, "RBF diagnostic print setting");
        t.Start();

        PrintSetting? existing = new FilteredElementCollector(doc)
            .OfClass(typeof(PrintSetting))
            .Cast<PrintSetting>()
            .FirstOrDefault(p => p.Name == settingName);

        if (existing is not null)
        {
            doc.Delete(existing.Id);
        }

        printManager.PrintSetup.SaveAs(settingName);

        t.Commit();

        printManager.Apply();
    }

    /// <summary>Диагностика: дефолтный формат бумаги драйвера на текущий момент (best-effort, не равен DEVMODE конкретного задания печати).</summary>
    private static void LogDriverDefaultPaperSize(string printerName, string formatName, PageOrientationType orientation)
    {
        try
        {
            var settings = new SysPrinterSettings { PrinterName = printerName };
            SysPaperSize current = settings.DefaultPageSettings.PaperSize;

            _logger.LogDebug("Driver default paper for {Format} {Orientation}: '{Name}' Kind={Kind} {Width}x{Height} (1/100in)",
                formatName, orientation, current.PaperName, current.Kind, current.Width, current.Height);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or System.Drawing.Printing.InvalidPrinterException)
        {
            _logger.LogDebug("Could not read driver default paper size: {Message}", ex.Message);
        }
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
        printParams.Zoom = 100;
        printParams.ZoomType = ZoomType.Zoom;
        printParams.HideScopeBoxes = true;
        printParams.ViewLinksinBlue = false;
        printParams.HideCropBoundaries = true;
        printParams.HideReforWorkPlanes = true;
        printParams.MaskCoincidentLines = false;
        printParams.HideUnreferencedViewTags = true;
        printParams.ReplaceHalftoneWithThinLines = false;
        printParams.MarginType = MarginType.PrinterLimit;
        printParams.RasterQuality = RasterQualityType.High;
        printParams.PaperPlacement = PaperPlacementType.Margins;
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
