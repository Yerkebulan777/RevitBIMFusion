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

        double proximity = UnitManager.MmToFoot(1000.0);

        var grids = doc.CollectElements(view.Id).OfClass<Grid>().Cast<Grid>().ToList();

        List<Grid> extremeGrids = ExtremeGridFinder.Find(grids);

        if (extremeGrids.Count < 3)
        {
            string errorMsg = "На виде найдено менее 3 крайних осей.";
            logger.LogWarning(errorMsg);
            TaskDialog.Show("AutoDimension", errorMsg);
            return false;
        }

        var allWalls = doc.CollectElements(view.Id).OfClass<Wall>().Cast<Wall>().ToList();

        List<Element> allDimmed = [];
        int chainsCreated = 0;

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                // Один Grid = одна наружная ось: каждая размерная цепочка строится отдельно вдоль
                // своей оси, а не объединяется со стенами других осей того же направления.
                foreach (Grid grid in extremeGrids)
                {
                    if (grid.Curve is Line gridLine)
                    {
                        List<Wall> walls = WallGridMatcher.Find(allWalls, grid, proximity);

                        if (walls.Count == 0)
                        {
                            continue;
                        }

                        var elements = walls.Cast<Element>().ToList();

                        if (DimensionService.TryCreateChain(doc, view, elements, gridLine, logger))
                        {
                            allDimmed.AddRange(walls);
                            chainsCreated++;
                        }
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
            logger.LogInformation("Auto-dimension completed successfully.");
            TaskDialog.Show("AutoDimension", $"Создано размерных цепочек: {chainsCreated}.");
        }
        else
        {
            logger.LogInformation("No exterior wall chains matched; nothing was dimensioned.");
            TaskDialog.Show("AutoDimension", "Не найдено подходящих наружных стен. Размеры не проставлены.");
        }

        return true;
    }
}
