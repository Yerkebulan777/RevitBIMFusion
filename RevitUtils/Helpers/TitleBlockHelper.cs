using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Подрезка viewport'ов под штамп и очистка мусора за границами штампа на листе.</summary>
public static class TitleBlockHelper
{
    /// <summary>Обрезает все viewport'ы на листе по границам штампа.
    /// Сохраняет исходные CropBox и CropBoxActive, восстанавливает их после печати
    /// через возвращаемый делегат. Вызвать restore() в finally после SubmitPrint.</summary>
    public static Action? CropViewportsToTitleblock(Document doc, ViewSheet sheet, ILogger? logger = null)
    {
        BoundingBoxXYZ? tbBox = GetTitleBlockBoundingBox(doc, sheet, logger);
        if (tbBox is null)
        {
            return null;
        }

        ICollection<ElementId> viewportIds = sheet.GetAllViewports();
        if (viewportIds.Count == 0)
        {
            return null;
        }

        // Сохраняем оригинальное состояние (CropBox + CropBoxActive) для restore
        var originalState = new Dictionary<ElementId, (BoundingBoxXYZ? CropBox, bool CropBoxActive)>();

        using Transaction tx = new(doc, "Crop viewports to titleblock");

        if (tx.Start() != TransactionStatus.Started)
        {
            logger?.LogError("Sheet {Number}: failed to start transaction", sheet.SheetNumber);
            return null;
        }

        try
        {
            foreach (ElementId vpId in viewportIds)
            {
                ProcessViewportCrop(doc, sheet, vpId, tbBox, originalState, logger);
            }

            _ = tx.Commit();

            // Возвращаем делегат для restore
            return () => RestoreViewStates(doc, originalState, logger);
        }
        catch (Exception ex)
        {
            if (!tx.HasEnded())
            {
                _ = tx.RollBack();
            }

            logger?.LogError(ex, "Sheet {Number}: failed to crop viewports", sheet.SheetNumber);
            return null;
        }
    }

    private static BoundingBoxXYZ? GetTitleBlockBoundingBox(Document doc, ViewSheet sheet, ILogger? logger)
    {
        FamilyInstance? titleBlock = FindTitleBlock(doc, sheet);
        if (titleBlock is null)
        {
            logger?.LogWarning("Sheet {Number}: no titleblock found", sheet.SheetNumber);
            return null;
        }

        BoundingBoxXYZ tbBox = titleBlock.get_BoundingBox(sheet);
        if (tbBox is null || !tbBox.Enabled)
        {
            logger?.LogWarning("Sheet {Number}: titleblock has no valid bounding box", sheet.SheetNumber);
            return null;
        }

        return tbBox;
    }

    private static void ProcessViewportCrop(Document doc, ViewSheet sheet, ElementId vpId, BoundingBoxXYZ tbBox, Dictionary<ElementId, (BoundingBoxXYZ? CropBox, bool CropBoxActive)> originalState, ILogger? logger)
    {
        if (doc.GetElement(vpId) is not Viewport vp)
        {
            return;
        }

        if (doc.GetElement(vp.ViewId) is not View view || view is ViewSheet)
        {
            return;
        }

        // Сохраняем оригинальное состояние
        originalState[vp.ViewId] = (view.CropBox, view.CropBoxActive);

        // BoundingBox viewport'а на листе
        BoundingBoxXYZ vpBox = vp.get_BoundingBox(sheet);
        if (vpBox is null || !vpBox.Enabled)
        {
            return;
        }

        // CropBox вида (в координатах вида)
        BoundingBoxXYZ cropBox = view.CropBox;
        if (cropBox is null)
        {
            return;
        }

        // Вычисляем transform: лист → вид
        Transform sheetToView = CalculateSheetToViewTransform(vpBox, cropBox);

        // 4 угла штампа в координатах вида
        XYZ[] corners =
        [
            sheetToView.OfPoint(tbBox.Min),
            sheetToView.OfPoint(new XYZ(tbBox.Max.X, tbBox.Min.Y, tbBox.Min.Z)),
            sheetToView.OfPoint(tbBox.Max),
            sheetToView.OfPoint(new XYZ(tbBox.Min.X, tbBox.Max.Y, tbBox.Min.Z)),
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

        logger?.LogDebug("Sheet {Number}: cropped {View} to titleblock", sheet.SheetNumber, view.Name);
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

    /// <summary>Вычисляет transform из координат листа в координаты вида
    /// на основе viewport bounding box (sheet) и crop box вида (view coords).</summary>
    private static Transform CalculateSheetToViewTransform(BoundingBoxXYZ vpBox, BoundingBoxXYZ cropBox)
    {
        double vpWidth = vpBox.Max.X - vpBox.Min.X;
        double vpHeight = vpBox.Max.Y - vpBox.Min.Y;
        double cropWidth = cropBox.Max.X - cropBox.Min.X;
        double cropHeight = cropBox.Max.Y - cropBox.Min.Y;

        if (Math.Abs(cropWidth) < 1e-9 || Math.Abs(cropHeight) < 1e-9)
        {
            return Transform.Identity;
        }

        double scaleX = vpWidth / cropWidth;
        double scaleY = vpHeight / cropHeight;

        // Transform: sheet → view
        // viewX = (sheetX - vpBox.Min.X) / scaleX + cropBox.Min.X
        // Аналогично для Y
        Transform result = Transform.Identity;
        result.BasisX = new XYZ(1.0 / scaleX, 0, 0);
        result.BasisY = new XYZ(0, 1.0 / scaleY, 0);
        result.Origin = new XYZ(
            cropBox.Min.X - (vpBox.Min.X / scaleX),
            cropBox.Min.Y - (vpBox.Min.Y / scaleY),
            0);
        return result;
    }

    private static void RestoreViewStates(Document doc, Dictionary<ElementId, (BoundingBoxXYZ? CropBox, bool CropBoxActive)> originalState, ILogger? logger)
    {
        using Transaction tx = new(doc, "Restore viewport crops");

        if (tx.Start() != TransactionStatus.Started)
        {
            logger?.LogWarning("Failed to start restore transaction — viewports may remain cropped");
            return;
        }

        try
        {
            foreach (KeyValuePair<ElementId, (BoundingBoxXYZ? CropBox, bool CropBoxActive)> state in originalState)
            {
                ElementId viewId = state.Key;
                (BoundingBoxXYZ? cropBox, bool wasActive) = state.Value;

                if (doc.GetElement(viewId) is not View view)
                {
                    continue;
                }

                if (cropBox is not null)
                {
                    // CropBox можно установить только при активном CropBox
                    view.CropBoxActive = true;
                    view.CropBox = cropBox;
                }
                view.CropBoxActive = wasActive;
            }

            _ = tx.Commit();
        }
        catch (Exception ex)
        {
            if (!tx.HasEnded())
            {
                _ = tx.RollBack();
            }

            logger?.LogWarning(ex, "Failed to restore crop boxes — viewports may remain cropped");
        }
    }



}
