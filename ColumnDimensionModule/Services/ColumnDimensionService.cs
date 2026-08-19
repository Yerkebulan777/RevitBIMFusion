using Autodesk.Revit.DB;
using ColumnDimensionModule.Core;
using Microsoft.Extensions.Logging;

namespace ColumnDimensionModule.Services;

/// <summary>Отрисовка размеров одной колонны: два взаимно перпендикулярных ряда размеров, два уровня (второй и первый).</summary>
internal static class ColumnDimensionService
{
    // 2 мм текстового отступа в футах (масштабируется на вид).
    private const double TwoMmFt = 5.0 / 762.0;

    /// <summary>Образмеривает колонну. Исключение = колонна пропущена, команда продолжается.</summary>
    public static void DimensionColumn(FamilyInstance column, ColumnDimensionOptions options, ColumnDimensionContext context, ILogger logger)
    {
        if (column.Location is not LocationPoint locationPoint)
        {
            logger.LogWarning("Колонна {Id} пропущена: нет точки размещения", column.Id);
            return;
        }

        _ = context.Doc;

        _ = context.View;
        XYZ point = locationPoint.Point;
        XYZ hand = column.HandOrientation;
        XYZ facing = column.FacingOrientation;

        (double sizeX, double sizeY) = ColumnGeometryService.GetProfileSize(column);

        // Ось вдоль HandOrientation: размерная линия через центр, длина — габарит по X профиля.
        var boundHand = Line.CreateBound(point - (sizeX / 2 * hand), point + (sizeX / 2 * hand));
        if (!DimensionAxis(column, boundHand, dimDirection: hand, offsetDirection: facing.Negate(),
                crossSize: sizeY, gridDirection: facing, faceDirection: 0, options, context, logger))
        {
            return;
        }

        // Ось вдоль FacingOrientation: размерная линия через центр, длина — габарит по X профиля.
        var boundFacing = Line.CreateBound(point - (sizeX / 2 * facing), point + (sizeX / 2 * facing));
        _ = DimensionAxis(column, boundFacing, dimDirection: facing, offsetDirection: hand,
            crossSize: sizeX, gridDirection: hand, faceDirection: 1, options, context, logger);
    }

    /// <summary>Один ряд размеров колонны (второй и первый уровни). false — сбой второго уровня, колонну пропускаем целиком.</summary>
    private static bool DimensionAxis(
        FamilyInstance column,
        Line bound,
        XYZ dimDirection,
        XYZ offsetDirection,
        double crossSize,
        XYZ gridDirection,
        int faceDirection,
        ColumnDimensionOptions options,
        ColumnDimensionContext context,
        ILogger logger)
    {
        Document doc = context.Doc;
        View view = context.View;

        var references = new ReferenceArray();
        foreach (Face face in ColumnGeometryService.GetFacesByDirection(context.GeometryOptions, column, faceDirection))
        {
            references.Append(face.Reference);
        }

        int scale = context.ViewScale;
        double twoMmScaled = TwoMmFt * scale;

        if (options.SecondRowEnabled)
        {
            XYZ offset = offsetDirection * (crossSize + options.SecondRowIndentFt);
            Dimension? dimension = CreateDimensionWithOffset(doc, view, bound, references, options.DimensionType, offset, logger);
            if (dimension is null)
            {
                return false;
            }

            double textWidth = TextMeasureService.MeasureTextWidth(doc, view, dimension.ValueString, context.MeasureTextTypeId, scale);
            if (textWidth > bound.Length)
            {
                XYZ position = dimension.TextPosition
                    + (dimDirection * ((bound.Length / 2) + (textWidth / 2) + twoMmScaled));
                SetDimensionTextPosition(doc, dimension, position);
            }
        }

        if (options.FirstRowEnabled)
        {
            Grid? grid = TryFindGrid(context.Grids, gridDirection, bound);
            if (grid is not null)
            {
                foreach (GeometryObject geometryObject in grid.get_Geometry(context.GeometryOptions))
                {
                    if (geometryObject is Line line)
                    {
                        references.Append(line.Reference);
                        break;
                    }
                }

                XYZ offset = offsetDirection * (crossSize + options.FirstRowIndentFt);
                Dimension? dimension = CreateDimensionWithOffset(doc, view, bound, references, options.DimensionType, offset, logger);
                if (dimension is not null)
                {
                    bool shiftLeft = true;
                    foreach (DimensionSegment segment in dimension.Segments)
                    {
                        double? segmentLength = segment.Value;
                        if (!segmentLength.HasValue)
                        {
                            continue;
                        }

                        double textWidth = TextMeasureService.MeasureTextWidth(doc, view, segment.ValueString, context.MeasureTextTypeId, scale);
                        if (textWidth <= segmentLength.Value)
                        {
                            continue;
                        }

                        double amount = (segmentLength.Value / 2) + (textWidth / 2) + twoMmScaled;
                        XYZ position = segment.TextPosition + ((shiftLeft ? -1 : 1) * dimDirection * amount);
                        SetSegmentTextPosition(doc, segment, position);
                        shiftLeft = !shiftLeft;
                    }
                }
            }
        }

        return true;
    }

    private static Dimension? CreateDimensionWithOffset(
        Document doc, View view, Line bound, ReferenceArray references, DimensionType dimensionType, XYZ offset, ILogger logger)
    {
        try
        {
            using Transaction transaction = new(doc);
            _ = transaction.Start("Создать размер колонны");

            Dimension dimension = doc.Create.NewDimension(view, bound, references, dimensionType);
            ElementTransformUtils.MoveElement(doc, dimension.Id, offset);

            _ = transaction.Commit();
            return dimension;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning("Не удалось создать размер: {Message}", ex.Message);
            return null;
        }
    }

    private static void SetDimensionTextPosition(Document doc, Dimension dimension, XYZ position)
    {
        using Transaction transaction = new(doc);
        _ = transaction.Start("Переместить текст размера");
        dimension.TextPosition = position;
        _ = transaction.Commit();
    }

    private static void SetSegmentTextPosition(Document doc, DimensionSegment segment, XYZ position)
    {
        using Transaction transaction = new(doc);
        _ = transaction.Start("Переместить текст сегмента размера");
        segment.TextPosition = position;
        _ = transaction.Commit();
    }

    /// <summary>Первая ось, пересекающая размерную линию и направленная параллельно gridDirection.</summary>
    private static Grid? TryFindGrid(IList<Grid> grids, XYZ gridDirection, Line bound)
    {
        foreach (Grid grid in grids)
        {
            if (grid.Curve is not Line gridLine)
            {
                continue;
            }

            if (!gridLine.Direction.IsAlmostEqualTo(gridDirection)
                && !gridLine.Direction.IsAlmostEqualTo(gridDirection.Negate()))
            {
                continue;
            }

            if (Intersects(grid.Curve, bound))
            {
                return grid;
            }
        }

        return null;
    }

    // WHY: Curve.Intersect(Curve) устарел: в Revit 2025.4+ он помечен Obsolete, в 2026 удалён.
    // 2026 — новый overload с CurveIntersectResultOption.Simple; 2025 — не-deprecated Intersect(Curve, out ...).
    private static bool Intersects(Curve first, Curve second)
    {
#if REVIT2026
        using CurveIntersectResult result = first.Intersect(second, CurveIntersectResultOption.Simple);
        return result.Result == SetComparisonResult.Overlap;
#elif REVIT2025
        IntersectionResultArray? results = null;
        try
        {
            return first.Intersect(second, out results) == SetComparisonResult.Overlap;
        }
        finally
        {
            results?.Dispose();
        }
#else
        return first.Intersect(second) == SetComparisonResult.Overlap;
#endif
    }
}
