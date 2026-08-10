using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Печать листа в файл: подготовка листа и SubmitPrint.</summary>
public static class SheetPrintHelper
{
    public static bool TryPrintSheetToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null)
    {
        if (!RefreshAndPrepareSheet(uidoc, sheet, logger, out string? failureReason))
        {
            logger?.LogWarning("Sheet {SheetNumber}: print failed — {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }

        PrintManager printManager = uidoc.Document.PrintManager;
        PrintParameters parameters = printManager.PrintSetup.CurrentPrintSetting.PrintParameters;

        logger?.LogInformation(
            "Sheet {SheetNumber}: PrintRange=Current, Zoom 100%, format {PaperName} {Orientation}",
            sheet.SheetNumber,
            parameters.PaperSize?.Name ?? "unknown",
            parameters.PageOrientation.ToString());

        // Revit SubmitPrint бросает "The files already exist!", если PrintToFileName уже на диске
        // (leftover от прошлого запуска / группы с тем же temp-именем). PDF24 overwrite тут не помогает.
        FileCleaner.DeleteExistsFile(outputPath, logger);

        printManager.PrintToFileName = outputPath;

        if (printManager.SubmitPrint(sheet))
        {
            Thread.Sleep(100);
            return true;
        }

        logger?.LogWarning("Sheet {SheetNumber}: print failed — SubmitPrint returned false", sheet.SheetNumber);
        return false;
    }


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

        if (!ViewHelper.OpenView(uidoc, sheet, logger))
        {
            failureReason = $"failed to activate sheet '{sheet.SheetNumber}'";
            return false;
        }

        if (!TitleBlockHelper.TryPrepareSheetLayout(doc, sheet, logger, out failureReason))
        {
            failureReason ??= "sheet layout failed";
            return false;
        }

        if (!TransactionHelper.CreateTransaction(doc, "Regenerate before print", doc.Regenerate, logger))
        {
            failureReason = "Regenerate before print failed";
            return false;
        }

        if (TitleBlockHelper.TryGetTitleBlockBoundingBox(sheet, out BoundingBoxXYZ? titleBlockBox) &&
            titleBlockBox is not null)
        {
            if (!ViewHelper.TryZoomToRectangle(uidoc, sheet, titleBlockBox, logger))
            {
                failureReason = "ZoomToRectangle to title block failed";
                return false;
            }
        }
        else if (!ViewHelper.TryZoomSheetNative(uidoc, sheet, logger))
        {
            failureReason = "native ZoomSheetSize failed";
            return false;
        }

        return true;
    }
}
