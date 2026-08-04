using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка наружного контура.</summary>
public static class PerimeterDimensionService
{
    private static readonly Color _perimeterColor = new(255, 0, 0);
    private const int PerimeterWeight = 10;

    public static int DrawDebugLines(View view, PerimeterFindResult perimeter, ILogger? logger = null)
    {
        PerimeterContourBuilder.BuildResult result = PerimeterContourBuilder.Build(perimeter, view, logger);

        if (result.Lines.Count == 0)
        {
            LogDebugContourSummary(result, 0, logger);
            return 0;
        }

        int drawn = DrawContourSides(view, result.Lines, logger);
        LogDebugContourSummary(result, drawn, logger);
        return drawn;
    }

    /// <summary>Рисует каждую валидную сторону в отдельной SubTransaction — ошибка одной не отменяет остальные.</summary>
    private static int DrawContourSides(View view, IReadOnlyList<Line> sides, ILogger? logger)
    {
        int drawn = 0;

        for (int index = 0; index < sides.Count; index++)
        {
            if (TryDrawSide(view, sides[index], index, logger))
            {
                drawn++;
            }
        }

        return drawn;
    }

    private static bool TryDrawSide(View view, Line line, int index, ILogger? logger)
    {
        using var subTransaction = new SubTransaction(view.Document);
        TransactionStatus startStatus = subTransaction.Start();

        if (startStatus != TransactionStatus.Started)
        {
            logger?.LogWarning(
                "Контур периметра: SubTransaction стороны {Index} не запущена, статус={Status}",
                index,
                startStatus);
            return false;
        }

        if (!PlanDebugLineHelper.TryDraw(view.Document, view, line, _perimeterColor, PerimeterWeight, null, "Контур периметра"))
        {
            RollBackOrThrow(subTransaction);
            logger?.LogWarning("Контур периметра: Revit API отклонил сторону {Index} — пропуск", index);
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
            "Контур периметра: SubTransaction стороны {Index} не зафиксирована, статус={Status}",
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

    private static void LogDebugContourSummary(PerimeterContourBuilder.BuildResult result, int drawn, ILogger? logger)
    {
        logger?.LogInformation(
            "Шаг 1c debug: контур стен — стен={Walls}, исходныхУчастков={SourceSegments}, natural={Natural}, продлений={Extension}, maxПродление={MaxExtensionMm} мм, сторон={Sides}, нарисовано={Drawn}/{Total}",
            result.WallCount,
            result.SourceSegmentCount,
            result.Stats.NaturalConnections,
            result.Stats.ExtensionConnections,
            UnitManager.FootToMm(result.Stats.MaxExtensionLength),
            result.Lines.Count,
            drawn,
            result.Lines.Count);
    }
}
