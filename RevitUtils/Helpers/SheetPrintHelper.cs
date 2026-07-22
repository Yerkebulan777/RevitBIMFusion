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

        return true;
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
