using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка наружного контура.</summary>
public static class PerimeterDimensionService
{
    private static readonly Color _contourColor = new(0, 0, 0);
    private static readonly Color _hangColor = new(255, 0, 0);
    private const int PerimeterWeight = 10;

    public static int DrawDebugLines(View view, PerimeterFindResult perimeter, ILogger? logger = null)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view,
            logger);

        PerimeterContourOffset.Result offset = PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid);
        int drawnValid = DrawLines(view, offset.Lines, _contourColor, "контур", logger);
        int drawnHang = DrawLines(view, result.HangLines, _hangColor, "контур: висящие", logger);
        int drawn = drawnValid + drawnHang;

        LogDebugContourSummary(result, offset, drawnValid, drawnHang, logger);
        return drawn;
    }

    /// <summary>Рисует каждую линию в отдельной SubTransaction — ошибка одной не отменяет остальные.</summary>
    private static int DrawLines(View view, IReadOnlyList<Line> lines, Color color, string context, ILogger? logger)
    {
        int drawn = 0;

        for (int index = 0; index < lines.Count; index++)
        {
            if (TryDrawLine(view, lines[index], color, context, index, logger))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static bool TryDrawLine(View view, Line line, Color color, string context, int index, ILogger? logger)
    {
        using var subTransaction = new SubTransaction(view.Document);
        TransactionStatus startStatus = subTransaction.Start();

        if (startStatus != TransactionStatus.Started)
        {
            logger?.LogWarning(
                "{Context}: сторона {Index}: SubTransaction не запущена ({Status})",
                context,
                index,
                startStatus);
            return false;
        }

        if (!PlanDebugLineHelper.TryDraw(view.Document, view, line, color, PerimeterWeight, null, context))
        {
            RollBackOrThrow(subTransaction);
            logger?.LogWarning("{Context}: сторона {Index} отклонена Revit API — пропуск", context, index);
            return false;
        }

        TransactionStatus commitStatus = subTransaction.Commit();

        if (commitStatus == TransactionStatus.Committed)
        {
            return true;
        }

        if (subTransaction.GetStatus() == TransactionStatus.Started)
        {
            RollBackOrThrow(subTransaction);
        }
        else if (subTransaction.GetStatus() != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"SubTransaction стороны {index} завершилась со статусом {subTransaction.GetStatus()}");
        }

        logger?.LogWarning(
            "{Context}: сторона {Index}: не зафиксирована ({Status})",
            context,
            index,
            commitStatus);
        return false;
    }

    private static void RollBackOrThrow(SubTransaction subTransaction)
    {
        TransactionStatus rollbackStatus = subTransaction.RollBack();

        if (rollbackStatus != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"Не удалось отменить SubTransaction контура, статус {rollbackStatus}");
        }
    }

    private static void LogDebugContourSummary(
        PerimeterContour.BuildResult result,
        PerimeterContourOffset.Result offset,
        int drawnValid,
        int drawnHang,
        ILogger? logger)
    {
        logger?.LogInformation(
            "контур: сторон {Sides} (offset {Offset}, fallback {Fallback}), нарисовано {DrawnValid}, висящих {HangDrawn}/{HangTotal}, стен {Elements}, осей-колонн {ColumnAxisInput}, стыков {Natural}+{Extension}",
            offset.Lines.Count,
            offset.OffsetCount,
            offset.FallbackCount,
            drawnValid,
            drawnHang,
            result.HangLines.Count,
            result.WallCount,
            result.ColumnAxisInputCount,
            result.Stats.NaturalConnections,
            result.Stats.ExtensionConnections);
    }
}
