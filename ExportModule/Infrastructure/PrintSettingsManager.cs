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

    /// <summary>
    /// Устанавливает параметры печати для группы формата.
    /// </summary>
    /// <param name="expectedPrinterName">Имя забронированного принтера (инвариант процесса).
    /// Сохраняется через весь стек вызовов: передаётся в SaveAsNamedPrintSetting →
    /// ApplyWithInvariant, где проверяется после Apply(). Вызывающему не нужен guard.</param>
    public static void SetupPrintSetting(Document doc, SheetFormatGroup group, SysPaperSize paperSize, string expectedPrinterName)
    {
        PrintManager printManager = doc.PrintManager;

        // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
        PaperSize revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);

        _logger.LogDebug("Revit PaperSize matched: '{Name}'", revitPaperSize.Name);

        // Локальная функция, а не разовый блок: если ApplyWithInvariant обнаружит drift
        // принтера, SelectNewPrintDriver сбросит InSession, и эти параметры нужно будет
        // применить заново перед повторным Apply() — см. SaveAsNamedPrintSetting.
        void ConfigureInSession()
        {
            IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
            PrintParameters printParameters = printSetting.PrintParameters;

            ApplyQualityParameters(printParameters);

            // Параметры формата: PaperSize, ориентация.
            printParameters.PaperSize = revitPaperSize;
            printParameters.PageOrientation = group.Orientation;

            printManager.PrintSetup.CurrentPrintSetting = printSetting;
        }

        ConfigureInSession();

        // Пользовательский формат бумаги применяется только к именованной настройке.
        // Apply внутри SaveAsNamedPrintSetting проверяется на drift принтера.
        string settingName = $"{group.FormatName}_{group.Orientation}";
        SaveAsNamedPrintSetting(doc, printManager, settingName, expectedPrinterName, ConfigureInSession);

        _logger.LogDebug("Print setting: {Format}, RevitPaperSize='{RevitPaperName}', SysPaperSize='{SysPaperName}' on {Printer}", group.FormatName, revitPaperSize.Name, paperSize.PaperName, printManager.PrinterName);
    }

    /// <summary>
    /// Точка обеспечения инварианта «один процесс = один принтер». Объединяет
    /// <see cref="PrintManager.Apply()"/> и проверку/восстановление забронированного
    /// принтера в один атомарный шаг: после Apply() InSession PrintSetting может
    /// навязать активному PrintManager'у чужой драйвер, запомненный от прошлого прогона.
    /// Helper детектирует расхождение и возвращает <paramref name="expectedPrinterName"/>.
    /// </summary>
    /// <param name="reapplySettings">Переприменяет настройки (цвет/бумага/именованный setting),
    /// которые вызывающий уже установил до первого Apply(). Нужно, т.к. восстановление
    /// принтера идёт через <see cref="PrintManager.SelectNewPrintDriver"/>, а тот сбрасывает
    /// InSession — без переприменения второй Apply() сохранил бы значения по умолчанию
    /// вместо запрошенных.</param>
    /// <remarks>
    /// Контракт: вызывать ВМЕСТО голого <c>printManager.Apply()</c> везде, где
    /// меняется PrintManager. Это устраняет риск забыть guard и централизует
    /// механику инварианта внутри сервиса (см. code-structure: service owns mechanics).
    /// Без guard Revit печатает на принтере, для которого не создан формат бумаги
    /// (формат создавался под expectedPrinterName) → 'PDF not produced'.
    /// </remarks>
    private static void ApplyWithInvariant(PrintManager printManager, string expectedPrinterName, Action reapplySettings)
    {
        printManager.Apply();

        if (printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _logger.LogWarning("PrintManager printer drifted to {Actual} (expected {Expected}) after Apply; re-selecting",
            printManager.PrinterName, expectedPrinterName);

        SelectPrintDriver(printManager, expectedPrinterName);

        // PrintToFile выставляется один раз в начале экспорта (SetupPrintManager) и больше
        // не трогается — если SelectNewPrintDriver сбрасывает его вместе с InSession,
        // последующие SubmitPrint ушли бы не в файл. Переустанавливаем на всякий случай.
        printManager.PrintToFile = true;

        // SelectNewPrintDriver сбрасывает InSession — без этого второй Apply() записал бы
        // дефолтные параметры драйвера вместо запрошенных цвета/бумаги/ориентации.
        reapplySettings();

        printManager.Apply();

        // Подтверждение: после re-select принтер действительно вернулся. Если нет —
        // это фатальное нарушение инварианта, дальнейшая печать бессмысленна.
        if (!printManager.PrinterName.Equals(expectedPrinterName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Printer invariant violated: expected '{expectedPrinterName}' but PrintManager is '{printManager.PrinterName}' "
                + "after re-select. Cannot guarantee one-process-one-printer contract.");
        }

        _logger.LogInformation("Printer invariant restored: {Printer}", printManager.PrinterName);
    }

    /// <summary>
    /// Сохраняет текущий InSession как именованный PrintSetting и делает его текущим.
    /// Перезаписывает существующий с тем же именем. Инвариант принтера обеспечивается
    /// внутри через <see cref="ApplyWithInvariant"/> — вызывающему не нужен отдельный guard.
    /// </summary>
    /// <param name="configureInSession">Переустанавливает параметры InSession (см. вызывающего);
    /// передаётся в <see cref="ApplyWithInvariant"/> вместе с повторным SaveAs, чтобы при
    /// восстановлении после drift принтера именованный setting пересоздался с теми же
    /// значениями, а не потерялся вместе со сброшенным InSession.</param>
    private static void SaveAsNamedPrintSetting(Document doc, PrintManager printManager, string settingName, string expectedPrinterName, Action configureInSession)
    {
        SaveAs(doc, printManager, settingName);

        ApplyWithInvariant(printManager, expectedPrinterName, () =>
        {
            configureInSession();
            SaveAs(doc, printManager, settingName);
        });
    }

    /// <summary>Сохраняет текущий InSession как именованный PrintSetting с именем <paramref name="settingName"/>,
    /// перезаписывая существующий с тем же именем, и делает его текущим.</summary>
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

        SelectPrintDriver(printManager, printerName);

        _logger.LogInformation("Print driver switched to {Printer}", printerName);
    }

    /// <summary>
    /// Сбрасывает CurrentPrintSetting на InSession и переключает драйвер на <paramref name="printerName"/>.
    /// SelectNewPrintDriver требует CurrentPrintSetting == InSession — иначе конфликтует
    /// с именованной настройкой (см. вызывающих: EnsureSelected, ApplyWithInvariant).
    /// </summary>
    private static void SelectPrintDriver(PrintManager printManager, string printerName)
    {
        _ = EnsureInSessionPrintSetting(printManager);
        printManager.SelectNewPrintDriver(printerName);
    }

    /// <summary>Устанавливает цветность печати один раз для всего экспорта (не зависит от формата листа).</summary>
    /// <param name="expectedPrinterName">Имя забронированного принтера — инвариант процесса.
    /// Проверяется внутри через <see cref="ApplyWithInvariant"/>.</param>
    public static void SetColorMode(Document doc, bool isColorEnabled, string expectedPrinterName)
    {
        PrintManager printManager = doc.PrintManager;
        ColorDepthType colorMode = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;

        // Локальная функция: переприменяется в ApplyWithInvariant, если SelectNewPrintDriver
        // сбросит InSession при восстановлении после drift принтера.
        void ConfigureColorMode()
        {
            IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
            printSetting.PrintParameters.ColorDepth = colorMode;
            printManager.PrintSetup.CurrentPrintSetting = printSetting;
        }

        ConfigureColorMode();

        ApplyWithInvariant(printManager, expectedPrinterName, ConfigureColorMode);

        _logger.LogInformation("Color mode set: {Mode} on {Printer}", colorMode, printManager.PrinterName);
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
