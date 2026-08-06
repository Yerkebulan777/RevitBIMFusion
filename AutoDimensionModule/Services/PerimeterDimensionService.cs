using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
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

        List<Line> offsetContour = PerimeterContourOffset.Apply(result.ContourLines, perimeter.FloodGrid, logger);
        int drawnValid = DrawLines(view, offsetContour, _contourColor, "Контур периметра", logger);
        int drawnHang = DrawLines(view, result.HangLines, _hangColor, "Контур периметра (висящий)", logger);
        int drawn = drawnValid + drawnHang;

        LogDebugContourSummary(result, offsetContour.Count, drawnValid, drawnHang, logger);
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
                "{Context}: SubTransaction стороны {Index} не запущена, статус={Status}",
                context,
                index,
                startStatus);
            return false;
        }

        if (!PlanDebugLineHelper.TryDraw(view.Document, view, line, color, PerimeterWeight, null, context))
        {
            RollBackOrThrow(subTransaction);
            logger?.LogWarning("{Context}: Revit API отклонил сторону {Index} — пропуск", context, index);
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
            "{Context}: SubTransaction стороны {Index} не зафиксирована, статус={Status}",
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
        int sideCount,
        int drawnValid,
        int drawnHang,
        ILogger? logger)
    {
        logger?.LogInformation(
            "Шаг 1c debug: контур — источников={SourceSegments} (осейКолонн={ColumnAxisInput}), элементов={Elements}, natural={Natural}, продлений={Extension}, maxПродление={MaxExtensionMm} мм, сторон={Sides} (нарисовано={DrawnValid}), висящихДиагностика={HangDrawn}/{HangTotal}",
            result.SourceSegmentCount,
            result.ColumnAxisInputCount,
            result.WallCount,
            result.Stats.NaturalConnections,
            result.Stats.ExtensionConnections,
            UnitManager.FootToMm(result.Stats.MaxExtensionLength),
            sideCount,
            drawnValid,
            drawnHang,
            result.HangLines.Count);
    }
}
