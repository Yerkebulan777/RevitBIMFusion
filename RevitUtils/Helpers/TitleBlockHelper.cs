using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

/// <summary>Подрезка viewport'ов под штамп и очистка мусора за границами штампа на листе.</summary>
public static class TitleBlockHelper
{
    /// <summary>Обрезает все viewport'ы на листе по границам штампа и скрывает элементы за пределами штампа —
    /// одна транзакция и один поиск штампа/bounding box на лист вместо двух.
    /// Использует пересечение рамки viewport'а и штампа, чтобы не расширять вид за текущие границы.
    /// Скрытие элементов — best-effort: его ошибка логируется, но не откатывает уже выполненную обрезку.
    /// Возвращает результат обрезки с причиной неудачи для диагностики.</summary>
    public static CropResult CropAndHideOutsideTitleblock(Document doc, ViewSheet sheet, ILogger? logger = null)
    {
        FamilyInstance? titleBlock = FindTitleBlock(doc, sheet);
        if (titleBlock is null)
        {
            return CropResult.Failed("no titleblock found");
        }

        BoundingBoxXYZ? tbBox = titleBlock.get_BoundingBox(sheet);
        if (tbBox is null || !tbBox.Enabled)
        {
            return CropResult.Failed("titleblock has no valid bounding box");
        }

        using Transaction trx = new(doc, "Crop viewports and hide elements outside titleblock");

        if (trx.Start() != TransactionStatus.Started)
        {
            return CropResult.Failed("failed to start crop transaction");
        }

        FailurePreprocessor preprocessor = FailureService.SetTransactionFailureOptions(trx);

        try
        {
            bool croppedAny = false;

            foreach (ElementId vpId in sheet.GetAllViewports())
            {
                croppedAny |= ProcessViewportCrop(doc, vpId, tbBox, sheet);
            }

            if (croppedAny)
            {
                doc.Regenerate();
            }

            TryHideElementsOutsideTitleblock(doc, sheet, tbBox, logger);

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

    private static bool ProcessViewportCrop(Document doc, ElementId vpId, BoundingBoxXYZ tbBox, ViewSheet sheet)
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

        if (view.Scale <= 0)
        {
            return false;
        }

        Outline vpOutline = vp.GetBoxOutline();

        DrawDebugBounds(doc, sheet, vpOutline);

        if (!TryGetSheetIntersection(tbBox, vpOutline, out XYZ sheetMin, out XYZ sheetMax))
        {
            return false;
        }

        bool axesSwapped = vp.Rotation != ViewportRotation.None;
        Transform sheetToView = CalculateSheetToViewTransform(vpOutline.MinimumPoint, view.Scale, axesSwapped, cropBox);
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

    /// <summary>Скрывает одним пакетным вызовом элементы на листе (не штамп, не viewport'ы, не лист),
    /// которые целиком находятся за пределами штампа. Ошибки логируются и не пробрасываются —
    /// вызывается внутри общей с обрезкой транзакции, и не должна откатывать уже выполненную обрезку.</summary>
    private static void TryHideElementsOutsideTitleblock(Document doc, ViewSheet sheet, BoundingBoxXYZ tbBox, ILogger? logger)
    {
        try
        {
            List<ElementId> toHide = FindElementsOutsideTitleblock(doc, sheet, tbBox, logger);
            if (toHide.Count == 0)
            {
                return;
            }

            List<ElementId> hideable = [.. toHide.Where(id => doc.GetElement(id)?.CanBeHidden(sheet) == true)];
            if (hideable.Count == 0)
            {
                return;
            }

            sheet.HideElements(hideable);
            logger?.LogInformation("Sheet {Number}: hidden {Count} element(s) outside titleblock",
                sheet.SheetNumber, hideable.Count);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Sheet {Number}: failed to hide elements", sheet.SheetNumber);
        }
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

    private static FamilyInstance? FindTitleBlock(Document doc, ViewSheet sheet)
    {
        return new FilteredElementCollector(doc, sheet.Id)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .FirstOrDefault();
    }

    private static void DrawDebugBounds(Document doc, ViewSheet sheet, Outline vpOutline)
    {
        GraphicsStyle redStyle = GetOrCreateDebugBoundsStyle(doc);

        XYZ min = vpOutline.MinimumPoint;
        XYZ max = vpOutline.MaximumPoint;

        XYZ p1 = new(min.X, min.Y, 0);
        XYZ p2 = new(max.X, min.Y, 0);
        XYZ p3 = new(max.X, max.Y, 0);
        XYZ p4 = new(min.X, max.Y, 0);

        Line[] edges =
        [
            Line.CreateBound(p1, p2),
            Line.CreateBound(p2, p3),
            Line.CreateBound(p3, p4),
            Line.CreateBound(p4, p1),
        ];

        foreach (Line edge in edges)
        {
            DetailCurve detailCurve = doc.Create.NewDetailCurve(sheet, edge);
            detailCurve.LineStyle = redStyle;
        }
    }

    private static GraphicsStyle GetOrCreateDebugBoundsStyle(Document doc)
    {
        const string styleName = "RBF Debug Bounds (red)";

        Category linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);

        Category? redCat = null;
        foreach (Category subCat in linesCat.SubCategories)
        {
            if (subCat.Name == styleName)
            {
                redCat = subCat;
                break;
            }
        }

        bool isNew = redCat is null;
        redCat ??= doc.Settings.Categories.NewSubcategory(linesCat, styleName);
        redCat.LineColor = new Color(255, 0, 0);
        redCat.SetLineWeight(16, GraphicsStyleType.Projection);

        if (isNew)
        {
            // NewSubcategory не гарантирует, что GraphicsStyle материализован в этой же
            // транзакции без Regenerate() — без этого GetGraphicsStyle ниже может вернуть
            // null, а присвоение LineStyle = null роняет транзакцию.
            doc.Regenerate();
        }

        return redCat.GetGraphicsStyle(GraphicsStyleType.Projection);
    }

    private static bool TryGetSheetIntersection(BoundingBoxXYZ tbBox, Outline vpOutline, out XYZ min, out XYZ max)
    {
        XYZ vpMin = vpOutline.MinimumPoint;
        XYZ vpMax = vpOutline.MaximumPoint;

        min = new XYZ(Math.Max(tbBox.Min.X, vpMin.X), Math.Max(tbBox.Min.Y, vpMin.Y), 0);
        max = new XYZ(Math.Min(tbBox.Max.X, vpMax.X), Math.Min(tbBox.Max.Y, vpMax.Y), 0);

        return max.X > min.X && max.Y > min.Y;
    }

    /// <summary>Вычисляет transform из координат листа в координаты вида, используя единый
    /// масштаб вида (View.Scale) вместо коэффициентов, выведенных из Viewport.GetBoxOutline().
    /// GetBoxOutline() включает аннотации/размерные линии за пределами CropBox (Annotation Crop
    /// почти всегда несимметричен по сторонам), поэтому раздельные scaleX/scaleY по ширине/высоте
    /// рамки расходились и давали перекошенный (обычно урезанный) CropBox.
    /// axesSwapped учитывает поворот видового экрана на листе (Viewport.Rotation != None),
    /// при котором горизонталь/вертикаль листа меняются местами с горизонталью/вертикалью вида.</summary>
    private static Transform CalculateSheetToViewTransform(XYZ sheetMin, int viewScale, bool axesSwapped, BoundingBoxXYZ cropBox)
    {
        // viewX = sheetX * viewScale + originX (или sheetY при axesSwapped) — Аналогично для Y.
        Transform result = Transform.Identity;
        if (axesSwapped)
        {
            result.BasisX = new XYZ(0, viewScale, 0);
            result.BasisY = new XYZ(viewScale, 0, 0);
            result.Origin = new XYZ(
                cropBox.Min.X - (sheetMin.Y * viewScale),
                cropBox.Min.Y - (sheetMin.X * viewScale),
                0);
        }
        else
        {
            result.BasisX = new XYZ(viewScale, 0, 0);
            result.BasisY = new XYZ(0, viewScale, 0);
            result.Origin = new XYZ(
                cropBox.Min.X - (sheetMin.X * viewScale),
                cropBox.Min.Y - (sheetMin.Y * viewScale),
                0);
        }
        return result;
    }
}
