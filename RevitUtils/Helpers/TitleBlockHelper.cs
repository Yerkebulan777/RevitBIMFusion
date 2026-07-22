using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;

namespace RevitUtils.Helpers;

/// <summary>Подготовка размещения на листе перед PDF-печатью.</summary>
public static class TitleBlockHelper
{
    /// <summary>Отступ рамки печати внутрь bbox шtampа (мм), для тестовой визуализации и zoom.</summary>
    private const double PrintFrameInsetMm = 1.0;
    /// <summary>Скрывает элементы на листе за пределами штампа и рисует отладочные рамки viewport'ов.
    /// CropBox видов не меняется — пересчёт обрезки скрывал содержимое видов узлов в PDF.
    /// Без штампа или bbox — успех без изменений.</summary>
    public static CropResult PrepareSheetLayout(Document doc, ViewSheet sheet, ILogger? logger = null)
    {
        if (FindTitleBlock(doc, sheet)?.get_BoundingBox(sheet) is not { Enabled: true } tbBox)
        {
            return CropResult.Ok();
        }

        using Transaction trx = new(doc, "Prepare sheet layout");

        if (trx.Start() != TransactionStatus.Started)
        {
            return CropResult.Failed("failed to start sheet layout transaction");
        }

        FailurePreprocessor preprocessor = FailureService.SetTransactionFailureOptions(trx);

        try
        {
            DrawDebugBoundsForViewports(doc, sheet);

            if (TryCreatePrintFrameBoundingBox(tbBox, out BoundingBoxXYZ printFrameBox))
            {
                DrawPrintFrameBounds(doc, sheet, printFrameBox);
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

    /// <summary>Bbox штампа на листе; без штампа — false.</summary>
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

    /// <summary>Рамка печати: bbox шtampа с отступом <see cref="PrintFrameInsetMm"/> мм внутрь.</summary>
    public static bool TryGetPrintFrameBoundingBox(ViewSheet sheet, out BoundingBoxXYZ? boundingBox)
    {
        boundingBox = null;

        if (!TryGetTitleBlockBoundingBox(sheet, out BoundingBoxXYZ? titleBlockBox) ||
            titleBlockBox is null ||
            !TryCreatePrintFrameBoundingBox(titleBlockBox, out BoundingBoxXYZ printFrameBox))
        {
            return false;
        }

        boundingBox = printFrameBox;
        return true;
    }

    private static bool TryCreatePrintFrameBoundingBox(BoundingBoxXYZ titleBlockBox, out BoundingBoxXYZ printFrameBox)
    {
        double insetFeet = UnitManager.MmToFoot(PrintFrameInsetMm);

        printFrameBox = new BoundingBoxXYZ
        {
            Min = new XYZ(
                titleBlockBox.Min.X + insetFeet,
                titleBlockBox.Min.Y + insetFeet,
                titleBlockBox.Min.Z),
            Max = new XYZ(
                titleBlockBox.Max.X - insetFeet,
                titleBlockBox.Max.Y - insetFeet,
                titleBlockBox.Max.Z),
            Enabled = true,
        };

        if (printFrameBox.Max.X <= printFrameBox.Min.X || printFrameBox.Max.Y <= printFrameBox.Min.Y)
        {
            printFrameBox.Enabled = false;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Zoom печати (%), при котором контуры viewport'ов влезают в рамку штампа.
    /// 100 — без уменьшения; меньше 100 — только если viewport выходит за bbox штампа.
    /// </summary>
    private static void TryHideElementsOutsideTitleblock(Document doc, ViewSheet sheet, BoundingBoxXYZ tbBox, ILogger? logger)
    {
        try
        {
            ElementId titleBlockCatId = new(BuiltInCategory.OST_TitleBlocks);
            List<ElementId> hideable = [];

            foreach (ElementId id in new FilteredElementCollector(doc, sheet.Id).WhereElementIsNotElementType().ToElementIds())
            {
                if (ShouldHideElement(doc, sheet, id, tbBox, titleBlockCatId, logger))
                {
                    Element? elem = doc.GetElement(id);
                    if (elem?.CanBeHidden(sheet) == true)
                    {
                        hideable.Add(id);
                    }
                }
            }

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

    private static bool ShouldHideElement(Document doc, ViewSheet sheet, ElementId id, BoundingBoxXYZ tbBox, ElementId titleBlockCatId, ILogger? logger)
    {
        Element? elem = doc.GetElement(id);
        if (elem is null or Viewport or ViewSheet)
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
                sheet.SheetNumber, id);
        }

        return isOutside;
    }

    private static FamilyInstance? FindTitleBlock(Document doc, ViewSheet sheet) =>
        new FilteredElementCollector(doc, sheet.Id)
            .OfCategory(BuiltInCategory.OST_TitleBlocks)
            .OfClass(typeof(FamilyInstance))
            .Cast<FamilyInstance>()
            .FirstOrDefault();

    private static void DrawDebugBoundsForViewports(Document doc, ViewSheet sheet)
    {
        GraphicsStyle redStyle = GetOrCreateDebugBoundsStyle(doc, "RBF Debug Bounds (red)", new Color(255, 0, 0));

        foreach (Outline outline in ViewHelper.GetViewportOutlines(sheet))
        {
            DrawRectangleBounds(doc, sheet, outline.MinimumPoint, outline.MaximumPoint, redStyle);
        }
    }

    private static void DrawPrintFrameBounds(Document doc, ViewSheet sheet, BoundingBoxXYZ printFrameBox)
    {
        GraphicsStyle greenStyle = GetOrCreateDebugBoundsStyle(doc, "RBF Print Frame (green)", new Color(0, 176, 0));
        DrawRectangleBounds(doc, sheet, printFrameBox.Min, printFrameBox.Max, greenStyle);
    }

    private static void DrawRectangleBounds(Document doc, ViewSheet sheet, XYZ min, XYZ max, GraphicsStyle lineStyle)
    {
        Line[] edges =
        [
            Line.CreateBound(new XYZ(min.X, min.Y, 0), new XYZ(max.X, min.Y, 0)),
            Line.CreateBound(new XYZ(max.X, min.Y, 0), new XYZ(max.X, max.Y, 0)),
            Line.CreateBound(new XYZ(max.X, max.Y, 0), new XYZ(min.X, max.Y, 0)),
            Line.CreateBound(new XYZ(min.X, max.Y, 0), new XYZ(min.X, min.Y, 0)),
        ];

        foreach (Line edge in edges)
        {
            DetailCurve detailCurve = doc.Create.NewDetailCurve(sheet, edge);
            detailCurve.LineStyle = lineStyle;
        }
    }

    private static GraphicsStyle GetOrCreateDebugBoundsStyle(Document doc, string styleName, Color lineColor)
    {
        Category linesCat = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);

        Category? styleCategory = null;
        foreach (Category subCat in linesCat.SubCategories)
        {
            if (subCat.Name == styleName)
            {
                styleCategory = subCat;
                break;
            }
        }

        bool isNew = styleCategory is null;
        styleCategory ??= doc.Settings.Categories.NewSubcategory(linesCat, styleName);
        styleCategory.LineColor = lineColor;
        styleCategory.SetLineWeight(16, GraphicsStyleType.Projection);

        if (isNew)
        {
            doc.Regenerate();
        }

        return styleCategory.GetGraphicsStyle(GraphicsStyleType.Projection);
    }
}
