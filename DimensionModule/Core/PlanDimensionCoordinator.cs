using Autodesk.Revit.DB;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        double proximity = UnitManager.MmToFoot(1000.0);

        List<Grid> extremeGrids = CollectExtremeGrids(doc, view.Id);

        if (extremeGrids.Count < 3)
        {
            return DimensionResult.Failure("Fewer than 3 extreme grids found in the view; auto-dimension needs at least 2 grid directions.");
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
                    if (grid.Curve is not Line gridLine)
                    {
                        continue;
                    }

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

            }, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
            return DimensionResult.Failure($"Auto-dimension failed: {ex.Message}");
        }

        if (chainsCreated > 0)
        {
            var uidoc = new Autodesk.Revit.UI.UIDocument(doc);
            uidoc.Selection.SetElementIds(allDimmed.Select(e => e.Id).ToList());
            logger.LogInformation("Auto-dimension completed successfully.");
        }

        return DimensionResult.Success(chainsCreated);
    }

    private static List<Grid> CollectExtremeGrids(Document doc, ElementId viewId) =>
        ExtremeGridFinder.Find(doc.CollectElements(viewId).OfClass<Grid>().Cast<Grid>().ToList());
}
