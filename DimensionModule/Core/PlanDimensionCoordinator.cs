using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public bool Execute(ViewPlan view)
    {
        Document doc = view.Document;

        var allWalls = doc.CollectElements(view.Id).OfClass<Wall>().Cast<Wall>().ToList();
        logger.LogInformation("View '{View}': collected {Walls} walls", view.Name, allWalls.Count);

        // Шаг 1: оставить только стены наружного периметра (геометрический луч-тест).
        List<Wall> perimeter = ExteriorWallFinder.FindPerimeterWalls(allWalls, logger);

        if (perimeter.Count < 2)
        {
            string errorMsg = "На виде не найдено наружных стен периметра (минимум 2).";
            TaskDialog.Show("AutoDimension", errorMsg);
            logger.LogWarning(errorMsg);
            return false;
        }

        // Шаг 2: разбить периметр на колинеарные группы — каждая группа = одна размерная цепочка.
        List<(XYZ Direction, List<Wall> Walls)> clusters = WallCollinearClusterer.Cluster(perimeter, logger);

        int chainsCreated = 0;
        int clustersSkipped = 0;
        List<Element> allDimmed = new(100);

        try
        {
            TransactionHelper.CreateTransaction(doc, "Debug dimension lines", () =>
            {
                foreach ((XYZ? direction, List<Wall>? walls) in clusters)
                {
                    if (walls.Count < 2)
                    {
                        clustersSkipped++;
                        logger.LogDebug("Cluster [{X:F2},{Y:F2}]: {Count} wall(s) < 2 — skipped", direction.X, direction.Y, walls.Count);
                        continue;
                    }

                    var elements = walls.Cast<Element>().ToList();

                    // Временно: рисуем отладочную линию вместо цепочки размеров.
                    if (DimensionService.TryDrawDebugChainLine(doc, view, elements, direction, logger))
                    {
                        allDimmed.AddRange(walls);
                        chainsCreated++;
                    }
                    else
                    {
                        clustersSkipped++;
                    }
                }
            }, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
            _ = TaskDialog.Show("AutoDimension", $"Сбой автоматической простановки размеров: {ex.Message}");
            return false;
        }

        if (chainsCreated > 0)
        {
            var uidoc = new UIDocument(doc);
            uidoc.Selection.SetElementIds(allDimmed.Select(e => e.Id).ToList());
            logger.LogInformation("Auto-dimension done: {Chains} chains, {Walls} walls dimmed, {Skipped} clusters skipped",
                chainsCreated, allDimmed.Count, clustersSkipped);
            _ = TaskDialog.Show("AutoDimension", $"Нарисовано отладочных линий цепочек: {chainsCreated}.");
        }
        else
        {
            logger.LogWarning("No wall chains matched ({Skipped} clusters skipped); nothing dimensioned", clustersSkipped);
            _ = TaskDialog.Show("AutoDimension", "Не найдено подходящих стен. Отладочные линии не построены.");
        }

        return true;
    }
}
