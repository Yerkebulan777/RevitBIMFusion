using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class SheetPrintHelper
{
    public static bool TryPrintSheetToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null) =>
        TryPrintSheetToFile(uidoc, sheet, outputPath, out _, logger);

    public static bool TryPrintSheetToFile(
        UIDocument uidoc, ViewSheet sheet, string outputPath, out IReadOnlyList<ElementId> hiddenIds, ILogger? logger = null)
    {
        if (!RefreshAndPrepareSheet(uidoc, sheet, logger, out string? failureReason, out hiddenIds))
        {
            TitleBlockHelper.RestoreHiddenElements(sheet, hiddenIds, logger);
            logger?.LogWarning("Sheet {SheetNumber}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }

        try
        {
            PrintManager printManager = uidoc.Document.PrintManager;

            FileCleaner.DeleteExistsFile(outputPath, logger);

            printManager.PrintToFileName = outputPath;

            if (printManager.SubmitPrint(sheet))
            {
                return true;
            }

            logger?.LogWarning("Sheet {SheetNumber}: SubmitPrint failed", sheet.SheetNumber);
            return false;
        }
        finally
        {
            TitleBlockHelper.RestoreHiddenElements(sheet, hiddenIds, logger);
        }
    }


    private static bool RefreshAndPrepareSheet(
        UIDocument uidoc,
        ViewSheet sheet,
        ILogger? logger,
        out string? failureReason,
        out IReadOnlyList<ElementId> hiddenIds)
    {
        failureReason = null;
        hiddenIds = [];

        foreach (View view in ViewHelper.GetPrintableSheetViews(sheet))
        {
            if (!ViewHelper.ActivateAndRefresh(uidoc, view, logger))
            {
                failureReason = "viewport refresh failed";
                return false;
            }
        }

        return ViewHelper.TryOpenZoomAndRefreshSheet(uidoc, sheet, out failureReason, out hiddenIds, logger);
    }



}
