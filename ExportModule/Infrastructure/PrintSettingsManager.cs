using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>
/// Управляет настройками печати Revit (<see cref="PrintParameters"/>) на уровне
/// текущего <c>InSession</c> PrintSetting — без создания постоянных именованных
/// настроек в документе.
/// <para>
/// Это позволяет переключать формат бумаги между группами листов внутри одного
/// экспорта, не модифицируя проект постоянно (транзакция не требуется).
/// </para>
/// <para>
/// Источник паттерна: <c>RevitBIMTool/Utils/ExportPDF/PrintSettingsManager.cs</c>.
/// Главное отличие — не вызываем <c>SaveAs</c>, остаёмся в InSession.
/// </para>
/// </summary>
public sealed class PrintSettingsManager(ILogger<PrintSettingsManager> logger)
{
    /// <summary>
    /// Устанавливает параметры печати для группы формата на текущий InSession PrintSetting.
    /// Применяет изменения через <c>PrintManager.Apply</c>; транзакция не требуется,
    /// т.к. InSession PrintSetting — транзитный объект.
    /// </summary>
    /// <param name="doc">Документ Revit (для доступа к PrintManager).</param>
    /// <param name="printerName">Имя принтера (для логов).</param>
    /// <param name="formatName">Имя формата (например <c>"A4"</c> или <c>"Custom 297 x 210"</c>).</param>
    /// <param name="orientation">Ориентация страницы (определяется по w/h группы).</param>
    /// <param name="colorEnabled">Цветная печать.</param>
    /// <param name="paperSize">PaperSize в System.Drawing.Printing (найденный или только что созданный).</param>
    /// <returns><c>true</c> если настройки успешно применены.</returns>
    public bool SetupPrintSetting(
        Document doc,
        string printerName,
        string formatName,
        PageOrientationType orientation,
        bool colorEnabled,
        SysPaperSize? paperSize)
    {
        if (doc is null)
        {
            throw new ArgumentNullException(nameof(doc));
        }

        if (string.IsNullOrWhiteSpace(formatName))
        {
            throw new ArgumentException("Format name must be specified", nameof(formatName));
        }

        if (paperSize is null)
        {
            logger.LogWarning("No PaperSize provided for format {Format}; cannot setup print setting", formatName);
            return false;
        }

        try
        {
            PrintManager printManager = doc.PrintManager;

            // Конвертация SysPaperSize (System.Drawing.Printing) → Revit PaperSize по имени.
            // PrintManager.PaperSizes содержит список, который Revit знает для текущего драйвера.
            PaperSize? revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);
            if (revitPaperSize is null)
            {
                logger.LogWarning("Revit PaperSize not found for {Format} on {Printer}", formatName, printerName);
                return false;
            }

            IPrintSetting printSetting = EnsureInSessionPrintSetting(printManager);
            PrintParameters pp = printSetting.PrintParameters;

            ApplyQualityParameters(pp);
            ApplyFormat(pp, revitPaperSize, orientation, colorEnabled);

            printManager.PrintSetup.CurrentPrintSetting = printSetting;
            printManager.Apply();

            logger.LogInformation(
                "Print setting applied: {Format} ({Width}x{Height} on {Printer})",
                formatName, paperSize.Width, paperSize.Height, printerName);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "SetupPrintSetting failed for {Format} on {Printer}", formatName, printerName);
            return false;
        }
    }

    /// <summary>
    /// Сбрасывает InSession PrintSetting к драйверу принтера.
    /// Вызывается после завершения экспорта — приводит PrintManager в нейтральное состояние.
    /// </summary>
    public void RestoreDefaultSettings(Document doc, string printerName)
    {
        if (doc is null)
        {
            throw new ArgumentNullException(nameof(doc));
        }

        try
        {
            PrintManager printManager = doc.PrintManager;
            EnsurePrinterSelected(printManager, printerName);

            printManager.PrintSetup.CurrentPrintSetting = printManager.PrintSetup.InSession;
            printManager.Apply();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RestoreDefaultSettings failed for {Printer}", printerName);
        }
    }

    /// <summary>
    /// Переключает <see cref="PrintSetup.CurrentPrintSetting"/> на <see cref="PrintSetup.InSession"/>
    /// (transient) — чтобы модификации не записывались в файл проекта.
    /// </summary>
    private static IPrintSetting EnsureInSessionPrintSetting(PrintManager printManager)
    {
        PrintSetup printSetup = printManager.PrintSetup;
        printSetup.CurrentPrintSetting = printSetup.InSession;
        return printSetup.CurrentPrintSetting;
    }

    /// <summary>
    /// Стандартные параметры качества печати (портированы из референса <c>RevitBIMTool</c>).
    /// Применяются к каждой группе — они одинаковы для всех форматов.
    /// </summary>
    private static void ApplyQualityParameters(PrintParameters pp)
    {
        pp.ViewLinksinBlue = false;
        pp.HideReforWorkPlanes = true;
        pp.HideUnreferencedViewTags = true;
        pp.HideCropBoundaries = true;
        pp.HideScopeBoxes = true;
        pp.MaskCoincidentLines = false;
        pp.ReplaceHalftoneWithThinLines = false;
        pp.ZoomType = ZoomType.Zoom;
        pp.Zoom = 100;
        pp.RasterQuality = RasterQualityType.Medium;
        pp.PaperPlacement = PaperPlacementType.Margins;
        pp.MarginType = MarginType.PrinterLimit;
        pp.HiddenLineViews = HiddenLineViewsType.VectorProcessing;
    }

    /// <summary>
    /// Параметры, специфичные для формата: PaperSize, ориентация, цвет.
    /// Меняются на каждой группе.
    /// </summary>
    private static void ApplyFormat(PrintParameters pp, PaperSize revitPaperSize, PageOrientationType orientation, bool colorEnabled)
    {
        pp.PaperSize = revitPaperSize;
        pp.PageOrientation = orientation;
        pp.ColorDepth = colorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;
    }

    private static void EnsurePrinterSelected(PrintManager printManager, string printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName)
            && !printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
        {
            printManager.SelectNewPrintDriver(printerName);
        }
    }

    private static PaperSize? FindRevitPaperSize(PrintManager printManager, string paperName)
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
