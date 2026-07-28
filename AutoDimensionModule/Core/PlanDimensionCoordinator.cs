using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Core;

// Размеры временно убраны — только выделение периметра.
// Восстановить по git: WallCollinearClusterer, DimensionService, WallExteriorGeometry.
public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        FilteredElementCollector collectedElements = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);

        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collectedElements, logger);

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.", logger);
        }

        var uidoc = new UIDocument(doc);
        uidoc.Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);

        return DimensionResult.Success(logger, $"Выделено наружных элементов: {perimeter.Count}");
    }
}
