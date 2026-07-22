using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Печать листа в файл: обновление viewport-видов, листа и SubmitPrint — одним непрерывным циклом.</summary>
public static class SheetPrintHelper
{
    /// <summary>
    /// Непосредственно перед печатью: обновляет каждый вид на листе → регенерирует → активирует лист →
    /// готовит размещение → финально обновляет лист → печатает в файл.
    /// </summary>
    public static bool TryPrintSheetToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null)
    {
        if (!RefreshAndPrepareSheet(uidoc, sheet, logger, out string? failureReason))
        {
            logger?.LogWarning("Sheet {SheetNumber}: print failed — {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }

        PrintManager printManager = uidoc.Document.PrintManager;

        if (!ApplySheetPrintSettings(uidoc, sheet, printManager, logger))
        {
            logger?.LogWarning(
                "Sheet {SheetNumber}: print settings apply failed — SubmitPrint will use current print settings",
                sheet.SheetNumber);
        }

        printManager.PrintToFileName = outputPath;

        if (printManager.SubmitPrint(sheet))
        {
            Thread.Sleep(100);
            return true;
        }

        logger?.LogWarning("Sheet {SheetNumber}: print failed — SubmitPrint returned false", sheet.SheetNumber);
        return false;
    }

    /// <summary>Связанный цикл обновления: виды на листе → регенерация → лист → layout → финальное обновление листа.</summary>
    private static bool RefreshAndPrepareSheet(UIDocument uidoc, ViewSheet sheet, ILogger? logger, out string? failureReason)
    {
        failureReason = null;
        Document doc = uidoc.Document;

        ViewHelper.LogSheetViewportDiagnostics(sheet, logger);

        foreach (View view in ViewHelper.GetPrintableSheetViews(sheet))
        {
            if (!ViewHelper.ActivateAndRefresh(uidoc, view, logger))
            {
                failureReason = $"failed to refresh viewport view '{view.Name}'";
                return false;
            }
        }

        if (!Regenerate(doc, "Regenerate after viewport views", logger, out failureReason))
        {
            return false;
        }

        if (!ViewHelper.OpenView(uidoc, sheet, logger))
        {
            failureReason = $"failed to activate sheet '{sheet.SheetNumber}'";
            return false;
        }

        if (!Regenerate(doc, "Regenerate after sheet activation", logger, out failureReason))
        {
            return false;
        }

        CropResult layout = TitleBlockHelper.PrepareSheetLayout(doc, sheet, logger);
        if (!layout.Success)
        {
            failureReason = layout.FailureReason ?? "sheet layout failed";
            return false;
        }

        if (!Regenerate(doc, "Regenerate after sheet layout", logger, out failureReason))
        {
            return false;
        }

        if (!ViewHelper.ActivateAndRefresh(uidoc, sheet, logger))
        {
            failureReason = $"failed to refresh sheet '{sheet.SheetNumber}' before print";
            return false;
        }

        ViewHelper.ZoomSheetSize(uidoc, sheet, logger);

        return true;
    }

    /// <summary>Custom ZoomSheetSize + PrintRange.Visible + Zoom 100%.</summary>
    private static bool ApplySheetPrintSettings(
        UIDocument uidoc,
        ViewSheet sheet,
        PrintManager printManager,
        ILogger? logger)
    {
        ViewHelper.ZoomSheetSize(uidoc, sheet, logger);

        if (!ApplyPrintSettings(uidoc.Document, printManager, logger))
        {
            return false;
        }

        logger?.LogInformation(
            "Sheet {SheetNumber}: print — Visible, Zoom 100% (custom ZoomSheetSize to print frame)",
            sheet.SheetNumber);

        return true;
    }

    private static bool ApplyPrintSettings(Document doc, PrintManager printManager, ILogger? logger)
    {
        PrintSetup printSetup = printManager.PrintSetup;

        if (printSetup.InSession is null)
        {
            printManager.SelectNewPrintDriver(printManager.PrinterName);
        }

        if (printSetup.InSession is null)
        {
            logger?.LogWarning("Print settings skipped: PrintSetup.InSession is unavailable");
            return false;
        }

        SyncInSessionFromCurrent(printManager);

        PrintParameters parameters = printSetup.InSession.PrintParameters;

        if (parameters.IsReadOnly)
        {
            logger?.LogWarning("Print settings skipped: InSession PrintParameters are read-only");
            return false;
        }

        printManager.PrintRange = PrintRange.Visible;

        // Revit API: ZoomType перед Zoom. Масштаб печати всегда 100%; fit — через ViewHelper.ZoomSheetSize.
        parameters.ZoomType = ZoomType.Zoom;
        parameters.Zoom = 100;
        printSetup.CurrentPrintSetting = printSetup.InSession;

        return TransactionHelper.CreateTransaction(doc, "Apply sheet print settings", printManager.Apply, logger);
    }

    private static void SyncInSessionFromCurrent(PrintManager printManager)
    {
        PrintSetup printSetup = printManager.PrintSetup;
        IPrintSetting current = printSetup.CurrentPrintSetting;

        if (current is null || ReferenceEquals(current, printSetup.InSession))
        {
            printSetup.CurrentPrintSetting = printSetup.InSession;
            return;
        }

        PrintParameters source = current.PrintParameters;
        PrintParameters target = printSetup.InSession!.PrintParameters;

        target.PaperSize = source.PaperSize;
        target.PageOrientation = source.PageOrientation;
        target.ColorDepth = source.ColorDepth;
        target.PaperPlacement = source.PaperPlacement;
        target.MarginType = source.MarginType;
        target.RasterQuality = source.RasterQuality;
        target.HiddenLineViews = source.HiddenLineViews;
        target.HideScopeBoxes = source.HideScopeBoxes;
        target.ViewLinksinBlue = source.ViewLinksinBlue;
        target.HideCropBoundaries = source.HideCropBoundaries;
        target.HideReforWorkPlanes = source.HideReforWorkPlanes;
        target.MaskCoincidentLines = source.MaskCoincidentLines;
        target.HideUnreferencedViewTags = source.HideUnreferencedViewTags;
        target.ReplaceHalftoneWithThinLines = source.ReplaceHalftoneWithThinLines;

        printSetup.CurrentPrintSetting = printSetup.InSession;
    }

    private static bool Regenerate(Document doc, string transactionName, ILogger? logger, out string? failureReason)
    {
        if (TransactionHelper.CreateTransaction(doc, transactionName, () => doc.Regenerate(), logger))
        {
            failureReason = null;
            return true;
        }

        failureReason = $"{transactionName} failed";
        return false;
    }
}
