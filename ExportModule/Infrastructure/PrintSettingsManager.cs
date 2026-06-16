using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using SysPaperSize = System.Drawing.Printing.PaperSize;

namespace ExportModule.Infrastructure;

/// <summary>
/// Управляет настройками печати Revit (<see cref="Autodesk.Revit.DB.PrintParameters"/>)
/// на уровне текущего <c>InSession</c> PrintSetting — без создания постоянных
/// именованных настроек в документе.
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
    /// <param name="printerName">Имя принтера (для выбора драйвера, если нужно).</param>
    /// <param name="formatName">Имя формата для логов (например <c>"A4"</c> или <c>"Custom 297 x 210"</c>).</param>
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
            PrintSetup printSetup = printManager.PrintSetup;

            // Убедимся, что используем InSession (transient) — не трогаем сохранённые настройки проекта.
            printSetup.CurrentPrintSetting = printSetup.InSession;
            IPrintSetting currentPrintSetting = printSetup.CurrentPrintSetting;
            PrintParameters printParameters = currentPrintSetting.PrintParameters;

            // Стандартные параметры качества — портированы из референса
            printParameters.ViewLinksinBlue = false;
            currentPrintSetting.PrintParameters.HideReforWorkPlanes = true;
            currentPrintSetting.PrintParameters.HideUnreferencedViewTags = true;
            currentPrintSetting.PrintParameters.HideCropBoundaries = true;
            currentPrintSetting.PrintParameters.HideScopeBoxes = true;
            currentPrintSetting.PrintParameters.MaskCoincidentLines = false;
            currentPrintSetting.PrintParameters.ReplaceHalftoneWithThinLines = false;
            currentPrintSetting.PrintParameters.ZoomType = ZoomType.Zoom;
            currentPrintSetting.PrintParameters.RasterQuality = RasterQualityType.Medium;
            currentPrintSetting.PrintParameters.PaperPlacement = PaperPlacementType.Margins;
            currentPrintSetting.PrintParameters.HiddenLineViews = HiddenLineViewsType.VectorProcessing;
            currentPrintSetting.PrintParameters.ColorDepth = colorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;
            currentPrintSetting.PrintParameters.PageOrientation = orientation;

            // PaperSize из WinSpool (в единицах 0.001 мм или 0.001 дюйма) → нужно преобразовать
            // в PaperSize из Revit (которое берётся из PrintManager.PaperSizes по имени).
            PaperSize? revitPaperSize = FindRevitPaperSize(printManager, paperSize.PaperName);
            if (revitPaperSize != null)
            {
                currentPrintSetting.PrintParameters.PaperSize = revitPaperSize;
                currentPrintSetting.PrintParameters.Zoom = 100;
                currentPrintSetting.PrintParameters.MarginType = MarginType.PrinterLimit;

                printManager.PrintSetup.CurrentPrintSetting = currentPrintSetting;
                printManager.Apply();

                logger.LogInformation("Print setting applied: {Format} ({Width}x{Height} on {Printer})",
                    formatName, paperSize.Width, paperSize.Height, printerName);
                return true;
            }

            logger.LogWarning("Revit PaperSize not found for {Format} on {Printer}", formatName, printerName);
            return false;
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
            if (!string.IsNullOrWhiteSpace(printerName)
                && !printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
            {
                printManager.SelectNewPrintDriver(printerName);
            }

            printManager.PrintSetup.CurrentPrintSetting = printManager.PrintSetup.InSession;
            printManager.Apply();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "RestoreDefaultSettings failed for {Printer}", printerName);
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
