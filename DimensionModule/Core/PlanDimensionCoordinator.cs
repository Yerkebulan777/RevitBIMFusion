using Autodesk.Revit.DB;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public void Execute(ViewPlan view)
    {
        Document doc = view.Document;

        double proximity = UnitManager.MmToFoot(1000.0);

        List<Grid> extremeGrids = CollectExtremeGrids(doc, view.Id);

        if (extremeGrids.Count < 3)
        {
            return;
        }

        var allWalls = doc.CollectElements(view.Id).OfClass<Wall>().Cast<Wall>().ToList();

        List<Element> allDimmed = [];
        bool anyCreated = false;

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

                    List<Wall> walls = WallsNearGrids(allWalls, grid, proximity);

                    if (walls.Count == 0)
                    {
                        continue;
                    }

                    allDimmed.AddRange(walls);

                    var elements = walls.Cast<Element>().ToList();

                    anyCreated |= DimensionService.TryCreateChain(doc, view, elements, gridLine, logger);
                }

            }, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
            return;
        }
        finally
        {
            if (anyCreated)
            {
                var uidoc = new Autodesk.Revit.UI.UIDocument(doc);
                uidoc.Selection.SetElementIds(allDimmed.Select(e => e.Id).ToList());
                logger.LogInformation("Auto-dimension completed successfully.");
            }
        }
    }

    private static List<Grid> CollectExtremeGrids(Document doc, ElementId viewId) =>
        ExtremeGridFinder.Find(doc.CollectElements(viewId).OfClass<Grid>().Cast<Grid>().ToList());

    private static List<Wall> WallsNearGrids(IList<Wall> walls, Grid grid, double maxDist)
    {
        List<Wall> result = [];
        if (grid.Curve is not Line gl)
        {
            return result;
        }

        XYZ gDir = gl.Direction.Normalize();
        XYZ gOrigin = gl.GetEndPoint(0);

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ wDir = wl.Direction.Normalize();
            if (!VectorHelper.IsParallel(wDir, gDir))
            {
                continue;
            }

            XYZ wMid = wl.Evaluate(0.5, true);
            if (VectorHelper.DistanceToLine(wMid, gOrigin, gDir) <= maxDist)
            {
                result.Add(wall);
            }
        }
        return result;
    }
}
