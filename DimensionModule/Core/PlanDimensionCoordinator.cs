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

        double proximity = UnitManager.MmToFoot(1500.0);

        var grids = doc.CollectElements(view.Id).OfClass<Grid>().Cast<Grid>().ToList();
        logger.LogInformation("View '{View}': collected {Grids} grids", view.Name, grids.Count);

        List<Grid> extremeGrids = ExtremeGridFinder.Find(grids, logger);

        if (extremeGrids.Count < 3)
        {
            string errorMsg = "На виде найдено менее 3 крайних осей.";
            TaskDialog.Show("AutoDimension", errorMsg);
            logger.LogWarning(errorMsg);
            return false;
        }

        var allWalls = doc.CollectElements(view.Id).OfClass<Wall>().Cast<Wall>().ToList();
        logger.LogInformation("Collected {Walls} walls", allWalls.Count);

        List<Element> allDimmed = [];
        int chainsCreated = 0;
        int gridsSkipped = 0;

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                // Один Grid = одна наружная ось: каждая размерная цепочка строится отдельно вдоль
                // своей оси, а не объединяется со стенами других осей того же направления.
                foreach (Grid grid in extremeGrids)
                {
                    if (grid.Curve is not Line gridLine)
                    {
                        gridsSkipped++;
                        logger?.LogDebug("Grid '{Name}' is not linear — skipped", grid.Name);
                        continue;
                    }

                    List<Wall> walls = WallGridMatcher.Find(allWalls, grid, proximity, logger);

                    if (walls.Count == 0)
                    {
                        gridsSkipped++;
                        logger?.LogDebug("Grid '{Name}': no matching walls — skipped", grid.Name);
                        continue;
                    }

                    var elements = walls.Cast<Element>().ToList();

                    if (DimensionService.TryCreateChain(doc, view, elements, gridLine, logger))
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
            TaskDialog.Show("AutoDimension", $"Сбой автоматической простановки размеров: {ex.Message}");
            return false;
        }

        if (chainsCreated > 0)
        {
            var uidoc = new Autodesk.Revit.UI.UIDocument(doc);
            uidoc.Selection.SetElementIds(allDimmed.Select(e => e.Id).ToList());
            logger.LogInformation("Auto-dimension done: {Chains} chains, {Walls} walls dimmed, {Skipped} grids skipped",
                chainsCreated, allDimmed.Count, gridsSkipped);
            TaskDialog.Show("AutoDimension", $"Создано размерных цепочек: {chainsCreated}.");
        }
        else
        {
            logger.LogWarning("No exterior wall chains matched ({Skipped} grids skipped); nothing dimensioned", gridsSkipped);
            TaskDialog.Show("AutoDimension", "Не найдено подходящих наружных стен. Размеры не проставлены.");
        }

        return true;
    }
}
