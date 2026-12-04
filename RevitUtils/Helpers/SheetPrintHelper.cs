using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public readonly record struct SheetPrintOutcome(bool Success, IReadOnlyList<ElementId> HiddenIds, (double U, double V)? Origin = null);

public static class SheetPrintHelper
{
    public static bool TryPrintSheetToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null) =>
        TryPrintSheetToFile(uidoc, sheet, outputPath, out _, logger);

    public static bool TryPrintSheetToFile(
        UIDocument uidoc, ViewSheet sheet, string outputPath, out IReadOnlyList<ElementId> hiddenIds, ILogger? logger = null)
    {
        SheetPrintOutcome outcome = PrintSheetToFile(uidoc, sheet, outputPath, logger);
        hiddenIds = outcome.HiddenIds;
        return outcome.Success;
    }

    public static SheetPrintOutcome PrintSheetToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null)
    {
        if (!RefreshAndPrepareSheet(uidoc, sheet, logger, out string? failureReason, out IReadOnlyList<ElementId> hiddenIds))
        {
            TitleBlockHelper.RestoreHiddenElements(sheet, hiddenIds, logger);
            logger?.LogWarning("Sheet {SheetNumber}: {Reason}", sheet.SheetNumber, failureReason);
            return new SheetPrintOutcome(false, hiddenIds);
        }

        return SubmitPreparedPrint(uidoc.Document, sheet, outputPath, hiddenIds, logger);
    }

    public static SheetPrintOutcome PrintTitleBlockToFile(UIDocument uidoc, ViewSheet sheet, string outputPath, ILogger? logger = null)
    {
        if (!ViewHelper.TryOpenZoomAndRefreshTitleBlocks(uidoc, sheet, out string? failureReason, out IReadOnlyList<ElementId> hiddenIds, logger))
        {
            TitleBlockHelper.RestoreHiddenElements(sheet, hiddenIds, logger);
            logger?.LogWarning("Sheet {SheetNumber}: {Reason}", sheet.SheetNumber, failureReason);
            return new SheetPrintOutcome(false, hiddenIds);
        }

        return SubmitPreparedPrint(uidoc.Document, sheet, outputPath, hiddenIds, logger);
    }

    private static SheetPrintOutcome SubmitPreparedPrint(Document doc, ViewSheet sheet, string outputPath, IReadOnlyList<ElementId> hiddenIds, ILogger? logger)
    {
        try
        {
            using BoundingBoxUV outline = sheet.Outline;
            (double U, double V)? origin = outline is not null && outline.Min.U <= outline.Max.U && outline.Min.V <= outline.Max.V
                ? (outline.Min.U, outline.Min.V)
                : null;

            PrintManager printManager = doc.PrintManager;

            FileCleaner.DeleteExistsFile(outputPath, logger);

            printManager.PrintToFileName = outputPath;

            if (printManager.SubmitPrint(sheet))
            {
                return new SheetPrintOutcome(true, hiddenIds, origin);
            }

            logger?.LogWarning("Sheet {SheetNumber}: SubmitPrint failed", sheet.SheetNumber);
            return new SheetPrintOutcome(false, hiddenIds, origin);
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
