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

#if LEGACY_REVIT_UTILS_API
    public static CropResult PrepareSheetLayout(Document doc, ViewSheet sheet, ILogger? logger = null) =>
        TryPrepareSheetLayout(doc, sheet, logger, out string? failureReason)
            ? CropResult.Ok()
            : CropResult.Failed(failureReason ?? "sheet layout failed");
#endif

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

#if LEGACY_REVIT_UTILS_API
    public static bool TryGetPrintFrameBoundingBox(ViewSheet sheet, out BoundingBoxXYZ? boundingBox) =>
        TryGetTitleBlockBoundingBox(sheet, out boundingBox);
#endif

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
                if (elem?.CanBeHidden(sheet) != true || !IsElementOutsideTitleblock(elem, sheet, tbBox, titleBlockCatId, logger))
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
            logger?.LogInformation("Sheet {Number}: hidden {Count} element(s) outside titleblock",
                sheet.SheetNumber, hideable.Count);
            return true;
        }
        catch (Exception ex)
        {
            failureReason = "failed to hide elements outside titleblock";
            logger?.LogWarning(ex, "Sheet {Number}: {Reason}", sheet.SheetNumber, failureReason);
            return false;
        }
    }

    private static bool IsElementOutsideTitleblock(
        Element elem,
        ViewSheet sheet,
        BoundingBoxXYZ tbBox,
        ElementId titleBlockCatId,
        ILogger? logger)
    {
        if (elem is Viewport or ViewSheet)
        {
            return false;
        }

        if (elem is FamilyInstance fi && fi.Category?.Id == titleBlockCatId)
        {
            return false;
        }

        if (elem.get_BoundingBox(sheet) is not { Enabled: true } elemBox)
        {
            return false;
        }

        bool isOutside = elemBox.Max.X < tbBox.Min.X || elemBox.Min.X > tbBox.Max.X ||
                         elemBox.Max.Y < tbBox.Min.Y || elemBox.Min.Y > tbBox.Max.Y;

        if (isOutside)
        {
            logger?.LogDebug("Sheet {Number}: element {Id} outside titleblock — scheduled to hide",
                sheet.SheetNumber, elem.Id);
        }

        return isOutside;
    }

    private static FamilyInstance? FindTitleBlock(Document doc, ViewSheet sheet) =>
        new FilteredElementCollector(doc, sheet.Id)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .FirstOrDefault();
}
