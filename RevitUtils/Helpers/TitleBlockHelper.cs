using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

public static class TitleBlockHelper
{
    public static bool TryPrepareSheetLayout(Document doc, ViewSheet sheet, ILogger? logger, out string? failureReason)
        => TryPrepareSheetLayout(doc, sheet, logger, out failureReason, out _);


    public static bool TryPrepareSheetLayout(
        Document doc,
        ViewSheet sheet,
        ILogger? logger,
        out string? failureReason,
        out IReadOnlyList<ElementId> hiddenIds)
    {
        failureReason = null;
        hiddenIds = [];

        if (FindTitleBlock(doc, sheet)?.get_BoundingBox(sheet) is not { Enabled: true } tbBox)
        {
            return true;
        }

        using Transaction trx = new(doc, "Prepare sheet layout");

        if (trx.Start() != TransactionStatus.Started)
        {
            failureReason = "failed to start sheet layout transaction";
            return false;
        }

        FailurePreprocessor preprocessor = FailureService.SetTransactionFailureOptions(trx);

        try
        {
            if (!TryHideElementsOutsideTitleblock(doc, sheet, tbBox, logger, out failureReason, out IReadOnlyList<ElementId> toHide))
            {
                if (!trx.HasEnded())
                {
                    _ = trx.RollBack();
                }

                return false;
            }

            TransactionStatus commitStatus = trx.Commit();
            if (commitStatus == TransactionStatus.Committed)
            {
                hiddenIds = toHide;
                return true;
            }

            failureReason = string.IsNullOrWhiteSpace(preprocessor.Output)
                ? $"transaction ended with status {commitStatus}"
                : preprocessor.Output.AsSpan().Trim().ToString();

            return false;
        }
        catch
        {
            if (!trx.HasEnded())
            {
                _ = trx.RollBack();
            }

            throw;
        }
    }


    private static bool TryHideElementsOutsideTitleblock(
        Document doc,
        ViewSheet sheet,
        BoundingBoxXYZ tbBox,
        ILogger? logger,
        out string? failureReason,
        out IReadOnlyList<ElementId> hiddenIds)
    {
        failureReason = null;
        hiddenIds = [];

        try
        {
            ElementId titleBlockCatId = new(BuiltInCategory.OST_TitleBlocks);
            List<ElementId> hideable = [];

            foreach (ElementId id in new FilteredElementCollector(doc, sheet.Id).WhereElementIsNotElementType().ToElementIds())
            {
                Element? elem = doc.GetElement(id);
                if (elem?.CanBeHidden(sheet) != true || !IsElementOutsideTitleblock(elem, sheet, tbBox, titleBlockCatId))
                {
                    continue;
                }

                hideable.Add(id);
            }

            if (hideable.Count == 0)
            {
                return true;
            }

            sheet.HideElements(hideable);
            hiddenIds = hideable;
            logger?.LogDebug("Sheet {Number}: hid {Count} outside titleblock", sheet.SheetNumber, hideable.Count);
            return true;
        }
        catch (Exception ex)
        {
            failureReason = "hide outside titleblock failed";
            logger?.LogWarning(ex, "Sheet {Number}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }
    }


    public static void RestoreHiddenElements(ViewSheet sheet, IReadOnlyList<ElementId> hiddenIds, ILogger? logger = null)
    {
        if (hiddenIds.Count == 0)
        {
            return;
        }

        Document doc = sheet.Document;
        List<ElementId> existing = [.. hiddenIds.Where(id => doc.GetElement(id) is not null)];
        if (existing.Count == 0)
        {
            return;
        }

        try
        {
            if (!TransactionHelper.CreateTransaction(doc, "Restore sheet layout", () => sheet.UnhideElements(existing), logger))
            {
                logger?.LogWarning("Sheet {SheetNumber}: unhide transaction did not complete", sheet.SheetNumber);
            }
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ApplicationException or InvalidOperationException)
        {
            logger?.LogWarning(ex, "Sheet {SheetNumber}: unhide failed", sheet.SheetNumber);
        }
    }

    private static bool IsElementOutsideTitleblock(
        Element elem,
        ViewSheet sheet,
        BoundingBoxXYZ tbBox,
        ElementId titleBlockCatId)
    {
        if (elem is ViewSheet)
        {
            return false;
        }

        if (elem is FamilyInstance fi && fi.Category?.Id == titleBlockCatId)
        {
            return false;
        }

        XYZ min;
        XYZ max;
        if (elem is Viewport viewport)
        {
            Outline outline = viewport.GetBoxOutline();
            min = outline.MinimumPoint;
            max = outline.MaximumPoint;
        }
        else if (elem.get_BoundingBox(sheet) is { Enabled: true } elemBox)
        {
            min = elemBox.Min;
            max = elemBox.Max;
        }
        else
        {
            return false;
        }

        return IsBoxMostlyOutsideTitleblock(min, max, tbBox);
    }

    private static bool IsBoxMostlyOutsideTitleblock(XYZ min, XYZ max, BoundingBoxXYZ tbBox)
    {
        double area = (max.X - min.X) * (max.Y - min.Y);
        if (area <= 0)
        {
            return false;
        }

        double overlapW = Math.Min(max.X, tbBox.Max.X) - Math.Max(min.X, tbBox.Min.X);
        double overlapH = Math.Min(max.Y, tbBox.Max.Y) - Math.Max(min.Y, tbBox.Min.Y);
        double overlapArea = overlapW > 0 && overlapH > 0 ? overlapW * overlapH : 0;

        return overlapArea / area < 0.5;
    }

    private static FamilyInstance? FindTitleBlock(Document doc, ViewSheet sheet) =>
        new FilteredElementCollector(doc, sheet.Id)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .FirstOrDefault();
}
