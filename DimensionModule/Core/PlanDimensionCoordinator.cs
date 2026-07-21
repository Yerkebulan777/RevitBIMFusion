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

        // ponytail: DimensionService размерит только стены — заменяем сборную коллекцию
        // на наружные стены, отобранные по алгоритму Pekshev/FindExteriorWalls.
        List<Wall> wallCollector = WallHelper.FindExteriorWalls(collector);
        IList<Element> elements = wallCollector.Cast<Element>().ToList();

        if (elements.Count < 2)
        {
            logger.LogWarning("Auto-dimension skipped: fewer than 2 exterior walls found");
            return;
        }

        XYZ right = view.RightDirection.Normalize();
        XYZ up = view.UpDirection.Normalize();

        bool anyCreated = false;

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                anyCreated |= DimensionService.TryCreateChain(doc, view, elements, wallAxis: up, chainDirection: right, logger);
                anyCreated |= DimensionService.TryCreateChain(doc, view, elements, wallAxis: right, chainDirection: up, logger);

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
                uidoc.Selection.SetElementIds(elements.Select(e => e.Id).ToList());

                logger.LogInformation("Auto-dimension completed successfully.");
            }
        }
    }



}
