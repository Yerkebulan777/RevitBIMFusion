using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterDimensionService
{
    private const int PerimeterWeight = 10;

    public static int DrawDebugLines(
        View view, PerimeterFindResult perimeter, Workset? workset = null, ILogger? logger = null)
    {
        PerimeterContour.BuildResult result = PerimeterContour.Build(
            perimeter.RawWallSegments,
            perimeter.ColumnAxisSegments,
            view,
            logger);

        PerimeterContourOffset.Result offset = PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid);
        using var scope = new DebugWorksets.Scope(view.Document, workset);
        int drawnValid = DrawLines(view, offset.Lines, DebugWorksets.PerimeterColor, "контур", workset, logger);
        int drawnHang = DrawLines(view, result.HangLines, DebugWorksets.PerimeterHangColor, "контур: висящие", workset, logger);
        int drawn = drawnValid + drawnHang;

        LogDebugContourSummary(result, offset, drawnValid, drawnHang, logger);
        return drawn;
    }

    private static int DrawLines(
        View view, IReadOnlyList<Line> lines, Color color, string context, Workset? workset, ILogger? logger)
    {
        int drawn = 0;

        for (int index = 0; index < lines.Count; index++)
        {
            if (TryDrawLine(view, lines[index], color, context, index, workset, logger))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static bool TryDrawLine(
        View view, Line line, Color color, string context, int index, Workset? workset, ILogger? logger)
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

        if (!PlanDebugLineHelper.TryDraw(
                view.Document,
                view,
                line,
                color,
                PerimeterWeight,
                null,
                out _,
                context,
                workset: workset))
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
        logger?.LogDebug(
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
