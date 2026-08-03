using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Отладочная отрисовка наружного контура.</summary>
public static class PerimeterDimensionService
{
    private static readonly Color _perimeterColor = new(255, 0, 0);

    public static int DrawDebugLines(View view, PerimeterFindResult perimeter, IList<Element> collected, ILogger? logger = null)
    {
        if (perimeter.Grid is null)
        {
            logger?.LogWarning("Контур периметра: flood-fill сетка недоступна");
            return 0;
        }

        List<Wall> allWalls = [.. collected.OfType<Wall>()];
        PerimeterContourBuilder.BuildResult result =
            PerimeterContourBuilder.Build(perimeter, allWalls, view, logger);

        if (result.Lines.Count == 0)
        {
            LogDebugContourSummary(result, 0, logger);
            return 0;
        }

        int drawn = DrawContour(view, result.Lines, logger);
        LogDebugContourSummary(result, drawn, logger);
        return drawn;
    }

    private static int DrawContour(View view, IReadOnlyList<Line> contour, ILogger? logger)
    {
        using var subTransaction = new SubTransaction(view.Document);
        TransactionStatus startStatus = subTransaction.Start();

        if (startStatus != TransactionStatus.Started)
        {
            logger?.LogWarning("Контур периметра: SubTransaction не запущена, статус={Status}", startStatus);
            return 0;
        }

        foreach (Line line in contour)
        {
            if (PlanDebugLineHelper.TryDraw(view.Document, view, line, _perimeterColor, PlanDebugLineHelper.DefaultWeight, null, "Контур периметра"))
            {
                continue;
            }

            RollBackOrThrow(subTransaction);
            logger?.LogWarning("Контур периметра: Revit API отклонил сторону, все красные линии отменены");
            return 0;
        }

        TransactionStatus commitStatus = subTransaction.Commit();

        if (commitStatus == TransactionStatus.Committed)
        {
            return contour.Count;
        }

        if (subTransaction.GetStatus() == TransactionStatus.Started)
        {
            RollBackOrThrow(subTransaction);
        }
        else if (subTransaction.GetStatus() != TransactionStatus.RolledBack)
        {
            throw new InvalidOperationException($"SubTransaction контура завершилась со статусом {subTransaction.GetStatus()}");
        }

        logger?.LogWarning("Контур периметра: SubTransaction не зафиксирована, статус={Status}", commitStatus);
        return 0;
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
        GeometryUtils.TopologyStats topology = result.Graph.Topology;
        logger?.LogInformation(
            "Шаг 1c debug: красный контур — пересечений={Intersections}, контактов={Contacts}, контактовОтклонено={RejectedContacts}, дублей={Duplicates}, мостов={Bridged}, ветвей={Pruned}, graphBridges={GraphBridges}, граней={Faces}, компонент={Components}, gridРасхождений={GridDisagreements}, фасадFallback={FacadeFallbacks}, сторон={Sides}, geometry={Geometry}, нарисовано={Drawn}/{Total}",
            topology.PlanarIntersections,
            topology.AcceptedContacts,
            topology.RejectedContacts,
            topology.DuplicateEdges,
            topology.BridgedGaps,
            topology.PrunedEdges,
            topology.RemovedGraphBridges,
            topology.Faces,
            topology.CyclicComponents,
            topology.GridDisagreements,
            result.Graph.FacadeAxisFallbacks,
            result.Lines.Count,
            result.Geometry,
            drawn,
            result.Lines.Count);
    }
}
