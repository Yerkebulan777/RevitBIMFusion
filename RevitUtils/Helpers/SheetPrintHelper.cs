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
            logger?.LogWarning("Sheet {SheetNumber}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }

        PrintManager printManager = uidoc.Document.PrintManager;

        // Revit SubmitPrint бросает "The files already exist!", если PrintToFileName уже на диске
        // (leftover от прошлого запуска / группы с тем же temp-именем). PDF24 overwrite тут не помогает.
        FileCleaner.DeleteExistsFile(outputPath, logger);

        printManager.PrintToFileName = outputPath;

        if (printManager.SubmitPrint(sheet))
        {
            return true;
        }

        logger?.LogWarning("Sheet {SheetNumber}: SubmitPrint failed", sheet.SheetNumber);
        return false;
    }


    private static bool RefreshAndPrepareSheet(UIDocument uidoc, ViewSheet sheet, ILogger? logger, out string? failureReason)
    {
        failureReason = null;

        ViewHelper.LogSheetViewportDiagnostics(sheet, logger);

        foreach (View view in ViewHelper.GetPrintableSheetViews(sheet))
        {
            if (!ViewHelper.ActivateAndRefresh(uidoc, view, logger))
            {
                failureReason = "viewport refresh failed";
                return false;
            }
        }

        if (!ViewHelper.TryOpenZoomAndRefreshSheet(uidoc, sheet, out failureReason, logger))
        {
            return false;
        }

        return true;
    }
}
