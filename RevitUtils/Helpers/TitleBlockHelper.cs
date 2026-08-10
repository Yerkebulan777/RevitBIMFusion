using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

/// <summary>Подготовка размещения на листе перед PDF-печатью.</summary>
public static class TitleBlockHelper
{
    public static bool TryPrepareSheetLayout(Document doc, ViewSheet sheet, ILogger? logger, out string? failureReason)
    {
        failureReason = null;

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
            if (!TryHideElementsOutsideTitleblock(doc, sheet, tbBox, logger, out failureReason))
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

    /// <summary>Bbox title block на листе; без title block — false.</summary>
    public static bool TryGetTitleBlockBoundingBox(ViewSheet sheet, out BoundingBoxXYZ? boundingBox)
    {
        boundingBox = null;
        Document doc = sheet.Document;

        if (FindTitleBlock(doc, sheet)?.get_BoundingBox(sheet) is not { Enabled: true } box)
        {
            return false;
        }

        boundingBox = box;
        return true;
    }

    /// <summary>Физический размер листа по параметрам title block (мм).</summary>
    public static bool TryGetSheetSizeMm(ViewSheet sheet, out double widthMm, out double heightMm)
    {
        widthMm = 0;
        heightMm = 0;
        Document doc = sheet.Document;

        if (FindTitleBlock(doc, sheet) is not FamilyInstance titleBlock)
        {
            return false;
        }

        Parameter? widthParam = titleBlock.get_Parameter(BuiltInParameter.SHEET_WIDTH);
        Parameter? heightParam = titleBlock.get_Parameter(BuiltInParameter.SHEET_HEIGHT);

        if (widthParam is null || heightParam is null)
        {
            return false;
        }

        widthMm = UnitManager.FootToMm(widthParam.AsDouble());
        heightMm = UnitManager.FootToMm(heightParam.AsDouble());
        return widthMm > 0 && heightMm > 0;
    }

    private static bool TryHideElementsOutsideTitleblock(
        Document doc,
        ViewSheet sheet,
        BoundingBoxXYZ tbBox,
        ILogger? logger,
        out string? failureReason)
    {
        failureReason = null;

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

        // Viewport uses sheet outline; other elements use sheet bounding box.
        if (elem is Viewport viewport)
        {
            Outline outline = viewport.GetBoxOutline();
            return IsBoxMostlyOutsideTitleblock(
                outline.MinimumPoint.X, outline.MinimumPoint.Y,
                outline.MaximumPoint.X, outline.MaximumPoint.Y,
                tbBox);
        }

        if (elem.get_BoundingBox(sheet) is not { Enabled: true } elemBox)
        {
            return false;
        }

        return IsBoxMostlyOutsideTitleblock(
            elemBox.Min.X, elemBox.Min.Y, elemBox.Max.X, elemBox.Max.Y, tbBox);
    }

    /// <summary>True when AABB overlap with title block is less than half the box area (fully outside or &gt; half outside).</summary>
    private static bool IsBoxMostlyOutsideTitleblock(
        double minX,
        double minY,
        double maxX,
        double maxY,
        BoundingBoxXYZ tbBox)
    {
        double area = (maxX - minX) * (maxY - minY);
        if (area <= 0)
        {
            return false;
        }

        double overlapW = Math.Min(maxX, tbBox.Max.X) - Math.Max(minX, tbBox.Min.X);
        double overlapH = Math.Min(maxY, tbBox.Max.Y) - Math.Max(minY, tbBox.Min.Y);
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
