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

        List<List<Grid>> clusters = GridDirectionClusterer.Cluster(extremeGrids);

        List<Element> allDimmed = [];
        bool anyCreated = false;

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                foreach (List<Grid> cluster in clusters)
                {
                    List<Wall> walls = WallsNearGrids(allWalls, cluster, proximity);

                    if (walls.Count > 0)
                    {
                        allDimmed.AddRange(walls);

                        XYZ dir = VectorHelper.CanonicalGridDirection(((Line)cluster[0].Curve).Direction);

                        var elements = walls.Cast<Element>().ToList();

                        anyCreated |= DimensionService.TryCreateChain(doc, view, elements, dir, logger);
                    }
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

    private static List<Wall> WallsNearGrids(IList<Wall> walls, IList<Grid> grids, double maxDist)
    {
        List<Wall> result = [];
        if (grids.Count == 0)
        {
            return result;
        }

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ wDir = wl.Direction.Normalize();
            XYZ wMid = wl.Evaluate(0.5, true);

            foreach (Grid grid in grids)
            {
                if (grid.Curve is not Line gl)
                {
                    continue;
                }

                XYZ gDir = gl.Direction.Normalize();
                if (!VectorHelper.IsParallel(wDir, gDir))
                {
                    continue;
                }

                if (VectorHelper.DistanceToLine(wMid, gl.GetEndPoint(0), gDir) <= maxDist)
                {
                    result.Add(wall);
                    break;
                }
            }
        }
        return result;
    }
}
