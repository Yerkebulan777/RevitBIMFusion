using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

/// <summary>Подрезка viewport'ов под штамп и очистка мусора за границами штампа на листе.</summary>
public static class TitleBlockHelper
{
    /// <summary>Обрезает все viewport'ы на листе по границам штампа.
    /// Использует пересечение рамки viewport'а и штампа, чтобы не расширять вид за текущие границы.
    /// Возвращает результат с причиной неудачи для диагностики.</summary>
    public static CropResult CropViewportsToTitleblock(Document doc, ViewSheet sheet)
    {
        CropResult tbResult = TryGetTitleBlockBoundingBox(doc, sheet, out BoundingBoxXYZ? tbBox);
        if (tbResult is { Success: false })
        {
            return tbResult;
        }

        ICollection<ElementId> viewportIds = sheet.GetAllViewports();
        if (viewportIds.Count == 0)
        {
            return CropResult.Ok();
        }

        using Transaction trx = new(doc, "Crop viewports to titleblock");

        if (trx.Start() != TransactionStatus.Started)
        {
            return CropResult.Failed("failed to start crop transaction");
        }

        FailurePreprocessor preprocessor = FailureService.SetTransactionFailureOptions(trx);

        try
        {
            bool croppedAny = false;

            foreach (ElementId vpId in viewportIds)
            {
                croppedAny |= ProcessViewportCrop(doc, vpId, tbBox!);
            }

            if (croppedAny)
            {
                doc.Regenerate();
            }

            TransactionStatus commitStatus = trx.Commit();
            if (commitStatus == TransactionStatus.Committed)
            {
                return CropResult.Ok();
            }

            string reason = string.IsNullOrWhiteSpace(preprocessor.Output)
                ? $"transaction ended with status {commitStatus}"
                : preprocessor.Output.AsSpan().Trim().ToString();

            return CropResult.Failed(reason);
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

    private static CropResult TryGetTitleBlockBoundingBox(Document doc, ViewSheet sheet, out BoundingBoxXYZ? tbBox)
    {
        FamilyInstance? titleBlock = FindTitleBlock(doc, sheet);
        if (titleBlock is null)
        {
            tbBox = null;
            return CropResult.Failed("no titleblock found");
        }

        tbBox = titleBlock.get_BoundingBox(sheet);
        if (tbBox is null || !tbBox.Enabled)
        {
            tbBox = null;
            return CropResult.Failed("titleblock has no valid bounding box");
        }

        return CropResult.Ok();
    }

    private static bool ProcessViewportCrop(Document doc, ElementId vpId, BoundingBoxXYZ tbBox)
    {
        if (doc.GetElement(vpId) is not Viewport vp)
        {
            return false;
        }

        if (doc.GetElement(vp.ViewId) is not View view || view is ViewSheet)
        {
            return false;
        }

        BoundingBoxXYZ cropBox = view.CropBox;
        if (cropBox is null)
        {
            return false;
        }

        Outline vpOutline = vp.GetBoxOutline();
        if (!TryGetSheetIntersection(tbBox, vpOutline, out XYZ sheetMin, out XYZ sheetMax))
        {
            return false;
        }

        Transform sheetToView = CalculateSheetToViewTransform(vpOutline.MinimumPoint, vpOutline.MaximumPoint, cropBox);
        XYZ[] corners =
        [
            sheetToView.OfPoint(sheetMin),
            sheetToView.OfPoint(new XYZ(sheetMax.X, sheetMin.Y, sheetMin.Z)),
            sheetToView.OfPoint(sheetMax),
            sheetToView.OfPoint(new XYZ(sheetMin.X, sheetMax.Y, sheetMin.Z)),
        ];

        double minX = corners.Min(c => c.X);
        double minY = corners.Min(c => c.Y);
        double maxX = corners.Max(c => c.X);
        double maxY = corners.Max(c => c.Y);

        double zMin = cropBox.Min.Z;
        double zMax = cropBox.Max.Z;

        view.CropBoxActive = true;
        view.CropBox = new BoundingBoxXYZ
        {
            Min = new XYZ(minX, minY, zMin),
            Max = new XYZ(maxX, maxY, zMax),
            Enabled = true,
        };
        return true;
    }

    /// <summary>Скрывает элементы на листе (не штамп, не viewport'ы, не лист),
    /// которые целиком находятся за пределами штампа.</summary>
    public static void HideElementsOutsideTitleblock(Document doc, ViewSheet sheet, ILogger? logger = null)
    {
        FamilyInstance? titleBlock = FindTitleBlock(doc, sheet);
        if (titleBlock is null)
        {
            return;
        }

        BoundingBoxXYZ tbBox = titleBlock.get_BoundingBox(sheet);
        if (tbBox is null || !tbBox.Enabled)
        {
            return;
        }

        List<ElementId> toHide = FindElementsOutsideTitleblock(doc, sheet, tbBox, logger);

        if (toHide.Count == 0)
        {
            return;
        }

        HideElementsOnSheet(doc, sheet, toHide, logger);
    }

    private static List<ElementId> FindElementsOutsideTitleblock(Document doc, ViewSheet sheet, BoundingBoxXYZ tbBox, ILogger? logger)
    {
        List<ElementId> toHide = [];
        ElementId titleBlockCatId = new(BuiltInCategory.OST_TitleBlocks);

        ICollection<ElementId> allIds = new FilteredElementCollector(doc, sheet.Id)
            .WhereElementIsNotElementType()
            .ToElementIds();

        foreach (ElementId id in allIds)
        {
            if (ShouldHideElement(doc, sheet, id, tbBox, titleBlockCatId, logger))
            {
                toHide.Add(id);
            }
        }

        return toHide;
    }

    private static bool ShouldHideElement(Document doc, ViewSheet sheet, ElementId id, BoundingBoxXYZ tbBox, ElementId titleBlockCatId, ILogger? logger)
    {
        Element? elem = doc.GetElement(id);
        if (elem is null)
        {
            return false;
        }

        if (elem is FamilyInstance fi && fi.Category?.Id == titleBlockCatId)
        {
            return false;
        }

        if (elem is Viewport or ViewSheet)
        {
            return false;
        }

        BoundingBoxXYZ? elemBox = elem.get_BoundingBox(sheet);
        if (elemBox is null || !elemBox.Enabled)
        {
            return false;
        }

        bool isOutside = elemBox.Max.X < tbBox.Min.X || elemBox.Min.X > tbBox.Max.X ||
                         elemBox.Max.Y < tbBox.Min.Y || elemBox.Min.Y > tbBox.Max.Y;

        if (isOutside)
        {
            logger?.LogDebug("Sheet {Number}: element {Id} outside titleblock — scheduled to hide",
                sheet.SheetNumber, id);
        }

        return isOutside;
    }

    private static void HideElementsOnSheet(Document doc, ViewSheet sheet, List<ElementId> toHide, ILogger? logger)
    {
        using Transaction tx = new(doc, "Hide elements outside titleblock");

        if (tx.Start() != TransactionStatus.Started)
        {
            return;
        }

        try
        {
            foreach (ElementId id in toHide)
            {
                Element? elem = doc.GetElement(id);
                if (elem?.CanBeHidden(sheet) == true)
                {
                    sheet.HideElements([id]);
                }
            }

            _ = tx.Commit();

            logger?.LogInformation("Sheet {Number}: hidden {Count} element(s) outside titleblock",
                sheet.SheetNumber, toHide.Count);
        }
        catch (Exception ex)
        {
            if (!tx.HasEnded())
            {
                _ = tx.RollBack();
            }

            logger?.LogWarning(ex, "Sheet {Number}: failed to hide elements", sheet.SheetNumber);
        }
    }

    private static FamilyInstance? FindTitleBlock(Document doc, ViewSheet sheet)
    {
        return new FilteredElementCollector(doc, sheet.Id)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .FirstOrDefault();
    }

    private static bool TryGetSheetIntersection(BoundingBoxXYZ tbBox, Outline vpOutline, out XYZ min, out XYZ max)
    {
        XYZ vpMin = vpOutline.MinimumPoint;
        XYZ vpMax = vpOutline.MaximumPoint;

        min = new XYZ(Math.Max(tbBox.Min.X, vpMin.X), Math.Max(tbBox.Min.Y, vpMin.Y), 0);
        max = new XYZ(Math.Min(tbBox.Max.X, vpMax.X), Math.Min(tbBox.Max.Y, vpMax.Y), 0);

        return max.X > min.X && max.Y > min.Y;
    }

    /// <summary>Вычисляет transform из координат листа в координаты вида
    /// на основе viewport outline (sheet) и crop box вида (view coords).</summary>
    private static Transform CalculateSheetToViewTransform(XYZ sheetMin, XYZ sheetMax, BoundingBoxXYZ cropBox)
    {
        double vpWidth = sheetMax.X - sheetMin.X;
        double vpHeight = sheetMax.Y - sheetMin.Y;
        double cropWidth = cropBox.Max.X - cropBox.Min.X;
        double cropHeight = cropBox.Max.Y - cropBox.Min.Y;

        if (Math.Abs(cropWidth) < 1e-9 || Math.Abs(cropHeight) < 1e-9)
        {
            return Transform.Identity;
        }

        double scaleX = vpWidth / cropWidth;
        double scaleY = vpHeight / cropHeight;

        // Transform: sheet → view
        // viewX = (sheetX - sheetMin.X) / scaleX + cropBox.Min.X
        // Аналогично для Y
        Transform result = Transform.Identity;
        result.BasisX = new XYZ(1.0 / scaleX, 0, 0);
        result.BasisY = new XYZ(0, 1.0 / scaleY, 0);
        result.Origin = new XYZ(
            cropBox.Min.X - (sheetMin.X / scaleX),
            cropBox.Min.Y - (sheetMin.Y / scaleY),
            0);
        return result;
    }
}
