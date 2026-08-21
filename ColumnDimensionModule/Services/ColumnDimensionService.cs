using Autodesk.Revit.DB;
using ColumnDimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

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
        if (!DimensionAxis(column, boundHand, offsetDirection: facing.Negate(),
                crossSize: sizeY, gridDirection: facing, faceDirection: 0, options, context, logger))
        {
            return;
        }

        // Ось вдоль FacingOrientation: размерная линия через центр, длина — габарит по X профиля.
        var boundFacing = Line.CreateBound(point - (sizeX / 2 * facing), point + (sizeX / 2 * facing));
        _ = DimensionAxis(column, boundFacing, offsetDirection: hand,
            crossSize: sizeX, gridDirection: hand, faceDirection: 1, options, context, logger);
    }

    /// <summary>Один ряд размеров колонны (второй и первый уровни). false — сбой второго уровня, колонну пропускаем целиком.</summary>
    private static bool DimensionAxis(
        FamilyInstance column,
        Line bound,
        XYZ offsetDirection,
        double crossSize,
        XYZ gridDirection,
        int faceDirection,
        ColumnDimensionOptions options,
        ColumnDimensionContext context,
        ILogger logger)
    {
        View view = context.View;
        XYZ targetDirection = faceDirection == 0 ? column.HandOrientation : column.FacingOrientation;
        ReferenceArray references = DimensionHelper.GetColumnFaceReferences(column, targetDirection, context.GeometryOptions);

        if (options.SecondRowEnabled)
        {
            XYZ offset = offsetDirection * (crossSize + options.SecondRowIndentFt);
            Dimension? dimension = DimensionHelper.CreateDimension(view, bound, references, options.DimensionType, offset, logger);
            if (dimension is null)
            {
                logger.LogWarning("Колонна {ColumnId}, второй ряд: не удалось создать размер", column.Id);
                return false;
            }

            ShiftOverflowingEndTexts(dimension, bound, context, column.Id, "второй ряд", logger);
        }

        if (options.FirstRowEnabled)
        {
            Grid? grid = DimensionHelper.TryFindIntersectingGrid(context.Grids, bound, gridDirection);
            if (grid is not null)
            {
                Reference? gridRef = DimensionHelper.GetGridReference(grid, context.GeometryOptions);
                if (gridRef is not null)
                {
                    references.Append(gridRef);
                }

                XYZ offset = offsetDirection * (crossSize + options.FirstRowIndentFt);
                Dimension? dimension = DimensionHelper.CreateDimension(view, bound, references, options.DimensionType, offset, logger);
                if (dimension is not null)
                {
                    ShiftOverflowingEndTexts(dimension, bound, context, column.Id, "первый ряд", logger);
                }
                else
                {
                    logger.LogWarning("Колонна {ColumnId}, первый ряд: не удалось создать размер с сеткой {GridName}", column.Id, grid.Name);
                }
            }
            else
            {
                logger.LogDebug("Колонна {ColumnId}, первый ряд: пересекающая сетка (Grid) не найдена в направлении {GridDirection}, первый ряд пропущен", column.Id, gridDirection);
            }
        }

        return true;
    }

    private static void ShiftOverflowingEndTexts(Dimension dimension, Line bound, ColumnDimensionContext context, ElementId columnId, string rowName, ILogger logger)
    {
        logger.LogDebug("Колонна {ColumnId}, {RowName}: проверка сдвига текста размера {DimensionId}", columnId, rowName, dimension.Id);
        DimensionTextShiftHelper.ShiftOverflowingEndTexts(
            dimension,
            text => TextMeasureService.MeasureTextWidth(context.View, text ?? string.Empty, context.MeasureTextTypeId, context.ViewScale, logger),
            TwoMmFt * context.ViewScale,
            bound.Direction,
            logger);
    }
}

