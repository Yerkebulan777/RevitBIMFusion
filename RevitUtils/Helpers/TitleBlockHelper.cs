using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

public static class TitleBlockHelper
{
    private sealed record HideRequest(Document Doc, ViewSheet Sheet, string TransactionName, string FailureLabel, ILogger? Logger);

    /// <summary>Returns the bounds of the first title block on the sheet. The caller disposes the bounds.</summary>
    public static BoundingBoxXYZ? GetBounds(ViewSheet sheet)
    {
        using var collector = new FilteredElementCollector(sheet.Document, sheet.Id);
        Element? titleBlock = collector.OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilyInstance))
            .FirstElement();
        return titleBlock?.get_BoundingBox(sheet);
    }

    public static bool TryPrepareSheetLayout(
        Document doc,
        ViewSheet sheet,
        ILogger? logger,
        out string? failureReason,
        out IReadOnlyList<ElementId> hiddenIds)
    {
        failureReason = null;
        hiddenIds = [];

        try
        {
            using BoundingBoxXYZ? tbBox = GetBounds(sheet);
            if (tbBox is not { Enabled: true })
            {
                return true;
            }

            List<ElementId> hideable = CollectHideableOutsideTitleblock(doc, sheet, tbBox);
            if (hideable.Count == 0)
            {
                return true;
            }

            var request = new HideRequest(doc, sheet, "Prepare sheet layout", "hide outside titleblock failed", logger);
            return TryHideElements(request, hideable, out failureReason, out hiddenIds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            failureReason = "hide outside titleblock failed";
            logger?.LogWarning(ex, "Sheet {Number}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }
    }

    public static bool TryIsolateTitleBlocks(Document doc, ViewSheet sheet, ILogger? logger, out string? failureReason, out IReadOnlyList<ElementId> hiddenIds)
    {
        failureReason = null;
        hiddenIds = [];

        try
        {
            List<ElementId> hideable = CollectNonTitleBlockElements(doc, sheet, elem => !elem.IsHidden(sheet) && elem.CanBeHidden(sheet), out bool hasTitleBlock);
            if (!hasTitleBlock)
            {
                failureReason = "title block not found";
                return false;
            }

            if (hideable.Count == 0)
            {
                return true;
            }

            var request = new HideRequest(doc, sheet, "Isolate title blocks", "isolate title blocks failed", logger);
            return TryHideElements(request, hideable, out failureReason, out hiddenIds);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            failureReason = "isolate title blocks failed";
            logger?.LogWarning(ex, "Sheet {Number}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }
    }

    /// <summary>
    /// Deletes everything on the sheet except title blocks inside a transaction, runs <paramref name="action"/>
    /// and rolls the transaction back. Viewports cannot be hidden on a sheet, so deletion is the one way that drops them from a print.
    /// </summary>
    public static bool TryRunWithTitleBlocksOnly(Document doc, ViewSheet sheet, Func<bool> action, ILogger? logger, out string? failureReason)
    {
        failureReason = null;

        List<ElementId> removable = CollectNonTitleBlockElements(doc, sheet, elem => DocumentValidation.CanDeleteElement(doc, elem.Id), out bool hasTitleBlock);
        if (!hasTitleBlock)
        {
            failureReason = "title block not found";
            return false;
        }

        using Transaction trx = new(doc, "Keep title blocks only");
        if (trx.Start() != TransactionStatus.Started)
        {
            failureReason = "failed to start sheet elements removal transaction";
            return false;
        }

        try
        {
            if (removable.Count > 0)
            {
                _ = doc.Delete(removable);
                doc.Regenerate();
                logger?.LogDebug("Sheet {Number}: removed {Count} elements for title block print", sheet.SheetNumber, removable.Count);
            }

            if (!action())
            {
                failureReason = "print failed";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            failureReason = "sheet elements removal failed";
            logger?.LogWarning(ex, "Sheet {Number}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }
        finally
        {
            if (!trx.HasEnded())
            {
                _ = trx.RollBack();
            }
        }
    }

    public static void RestoreHiddenElements(ViewSheet sheet, IReadOnlyList<ElementId> hiddenIds, ILogger? logger = null)
    {
        if (hiddenIds.Count == 0)
        {
            return;
        }

        Document doc = sheet.Document;
        List<ElementId> existing = new(hiddenIds.Count);
        foreach (ElementId id in hiddenIds)
        {
            if (doc.GetElement(id) is not null)
            {
                existing.Add(id);
            }
        }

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

    private static bool TryHideElements(HideRequest request, List<ElementId> hideable, out string? failureReason, out IReadOnlyList<ElementId> hiddenIds)
    {
        failureReason = null;
        hiddenIds = [];

        using Transaction trx = new(request.Doc, request.TransactionName);

        if (trx.Start() != TransactionStatus.Started)
        {
            failureReason = $"failed to start {request.TransactionName.ToLowerInvariant()} transaction";
            return false;
        }

        FailurePreprocessor preprocessor = FailureService.SetTransactionFailureOptions(trx);

        try
        {
            request.Sheet.HideElements(hideable);
            request.Logger?.LogDebug("Sheet {Number}: hid {Count} elements ({Operation})", request.Sheet.SheetNumber, hideable.Count, request.TransactionName);

            TransactionStatus commitStatus = trx.Commit();
            if (commitStatus == TransactionStatus.Committed)
            {
                hiddenIds = hideable;
                return true;
            }

            failureReason = string.IsNullOrWhiteSpace(preprocessor.Output)
                ? $"transaction ended with status {commitStatus}"
                : preprocessor.Output.AsSpan().Trim().ToString();

            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            if (!trx.HasEnded())
            {
                _ = trx.RollBack();
            }

            failureReason = request.FailureLabel;
            request.Logger?.LogWarning(ex, "Sheet {Number}: {Reason}", request.Sheet.SheetNumber, failureReason);
            return false;
        }
    }

    private static List<ElementId> CollectHideableOutsideTitleblock(Document doc, ViewSheet sheet, BoundingBoxXYZ tbBox)
    {
        ElementId titleBlockCatId = new(BuiltInCategory.OST_TitleBlocks);
        List<ElementId> hideable = [];

        using FilteredElementCollector collector = new(doc, sheet.Id);
        foreach (Element elem in collector.WhereElementIsNotElementType())
        {
            if (elem is ViewSheet
                || IsTitleBlockOrNested(elem, titleBlockCatId)
                || elem.IsHidden(sheet)
                || !elem.CanBeHidden(sheet)
                || !IsElementOutsideTitleblock(elem, sheet, tbBox))
            {
                continue;
            }

            hideable.Add(elem.Id);
        }

        return hideable;
    }

    private static List<ElementId> CollectNonTitleBlockElements(Document doc, ViewSheet sheet, Func<Element, bool> canRemove, out bool hasTitleBlock)
    {
        hasTitleBlock = false;
        ElementId titleBlockCatId = new(BuiltInCategory.OST_TitleBlocks);
        List<ElementId> hideable = [];

        using FilteredElementCollector collector = new(doc, sheet.Id);
        foreach (Element elem in collector.WhereElementIsNotElementType())
        {
            if (elem is ViewSheet)
            {
                continue;
            }

            if (IsTitleBlockOrNested(elem, titleBlockCatId))
            {
                hasTitleBlock = true;
                continue;
            }

            if (elem is ScheduleSheetInstance { IsTitleblockRevisionSchedule: true } || !canRemove(elem))
            {
                continue;
            }

            hideable.Add(elem.Id);
        }

        return hideable;
    }

    private static bool IsTitleBlockOrNested(Element elem, ElementId titleBlockCatId)
    {
        for (Element? current = elem; current is FamilyInstance fi; current = fi.SuperComponent)
        {
            if (fi.Category?.Id == titleBlockCatId)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsElementOutsideTitleblock(Element elem, ViewSheet sheet, BoundingBoxXYZ tbBox)
    {
        XYZ min;
        XYZ max;
        if (elem is Viewport viewport)
        {
            using Outline outline = viewport.GetBoxOutline();
            min = outline.MinimumPoint;
            max = outline.MaximumPoint;
        }
        else if (elem.get_BoundingBox(sheet) is { Enabled: true } elemBox)
        {
            using (elemBox)
            {
                min = elemBox.Min;
                max = elemBox.Max;
            }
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
}
