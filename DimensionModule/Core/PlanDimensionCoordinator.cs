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

        FilteredElementCollector collector = doc.CollectElements(view.Id);
        collector = CategoryHelper.GetStructuraCollector(collector);

        if (0 == collector.GetElementCount())
        {
            logger.LogWarning("Auto-dimension skipped: document contains no elements");
            return;
        }

        var elements = collector.ToElements();
        XYZ right = view.RightDirection.Normalize();
        XYZ up = view.UpDirection.Normalize();

        bool anyCreated = false;

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                anyCreated |= WallDimensionService.TryCreateChain(doc, view, elements, wallAxis: up, chainDirection: right, offsetDirection: up.Negate(), logger);
                anyCreated |= WallDimensionService.TryCreateChain(doc, view, elements, wallAxis: right, chainDirection: up, offsetDirection: right.Negate(), logger);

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


}
