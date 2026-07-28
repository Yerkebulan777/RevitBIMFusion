using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;
        FilteredElementCollector collected = PlanViewElementCollector.CollectAndPrepare(doc, view, logger);
        List<Element> perimeter = PerimeterElementFinder.FindPerimeterElements(collected, logger);

        if (perimeter.Count == 0)
        {
            const string message = "Наружные элементы периметра не найдены.";
            logger.LogWarning(message);
            return DimensionResult.Failure(message);
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);
        logger.LogInformation("Выделено наружных элементов: {Count}", perimeter.Count);
        return DimensionResult.Success();
    }
}
