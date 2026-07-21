using Autodesk.Revit.DB;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger<PlanDimensionCoordinator> logger)
{
    public void Execute(ViewPlan view)
    {
        Document doc = view.Document;

        if (!CanDimension(doc, view, out string failureReason))
        {
            logger.LogWarning("Auto-dimension skipped: {Reason}", failureReason);
            return;
        }

        IList<Grid> grids = [.. doc.CollectElements().OfClass<Grid>().Cast<Grid>()];
        IList<Wall> walls = [.. doc.CollectElements().OfClass<Wall>().Cast<Wall>()];

        (IList<Grid> horizontalGrids, IList<Grid> verticalGrids) = GridDirectionGrouper.Group(grids, view);

        XYZ right = view.RightDirection.Normalize();
        XYZ up = view.UpDirection.Normalize();

        bool anyCreated = false;

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                anyCreated |= GridDimensionService.TryCreateChain(doc, view, verticalGrids, chainDirection: right, offsetDirection: up.Negate(), logger);
                anyCreated |= GridDimensionService.TryCreateChain(doc, view, horizontalGrids, chainDirection: up, offsetDirection: right.Negate(), logger);

                anyCreated |= WallDimensionService.TryCreateChain(doc, view, walls, wallAxis: up, chainDirection: right, offsetDirection: up.Negate(), logger);
                anyCreated |= WallDimensionService.TryCreateChain(doc, view, walls, wallAxis: right, chainDirection: up, offsetDirection: right.Negate(), logger);
            }, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
            return;
        }

        if (!anyCreated)
        {
            logger.LogWarning("No dimension chains could be created — need at least 2 grids or 2 walls in some direction.");
            return;
        }

        logger.LogInformation("Auto-dimension completed successfully.");
    }

    private static bool CanDimension(Document? doc, ViewPlan? view, out string failureReason)
    {
        if (doc is null || !doc.IsValidObject)
        {
            failureReason = "no active document";
            return false;
        }

        if (view is null || view.ViewType != ViewType.FloorPlan)
        {
            failureReason = "target view is not a Floor Plan";
            return false;
        }

        if (!doc.CollectElements().OfClass<Wall>().Any())
        {
            failureReason = "document contains no walls";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }
}
