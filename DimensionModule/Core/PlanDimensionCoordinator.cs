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

        PlanViewWallCollector.CollectResult collected = PlanViewWallCollector.Collect(doc, view, logger);

        // Шаг 1: concave hull по углам наружных граней (+ room separation); стены скрытые на виде включены.
        List<Wall> perimeter = ExteriorWallFinder.FindPerimeterWalls(collected.Walls, collected.SeparationHullPoints, logger);
        XYZ buildingCentroid = ExteriorWallFinder.ComputeBuildingCentroid(collected.Walls);

        if (perimeter.Count > 3)
        {
            // Шаг 2: разбить периметр на колинеарные группы — каждая группа = одна размерная цепочка.
            List<(XYZ Direction, List<Wall> Walls)> clusters = WallCollinearClusterer.Cluster(perimeter, logger);

            int chainsCreated = 0;
            List<Element> allDimmed = new(100);

            try
            {
                _ = TransactionHelper.CreateTransaction(doc, "Debug dimension lines", () =>
                {
                    foreach ((XYZ direction, List<Wall> walls) in clusters)
                    {
                        if (walls.Count < 2)
                        {
                            logger.LogDebug("Cluster [{X:F2},{Y:F2}]: {Count} wall(s) < 2 — skipped", direction.X, direction.Y, walls.Count);
                            continue;
                        }

                        var elements = walls.Cast<Element>().ToList();

                        // Временно: рисуем отладочную линию вместо цепочки размеров.
                        if (DimensionService.TryDrawDebugChainLine(doc, view, elements, direction, buildingCentroid, logger))
                        {
                            allDimmed.AddRange(walls);
                            chainsCreated++;
                        }
                    }
                }, logger);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
                _ = TaskDialog.Show("AutoDimension", $"Сбой автоматической простановки размеров: {ex.Message}");
                chainsCreated = 0;
            }

            if (chainsCreated > 0)
            {
                var uidoc = new UIDocument(doc);
                uidoc.Selection.SetElementIds([.. allDimmed.Select(e => e.Id)]);
                logger.LogInformation("Auto-dimension done: {Chains} chains, {Walls} walls dimmed", chainsCreated, allDimmed.Count);
                return true;
            }

            return false;
        }

        return false;
    }
}
