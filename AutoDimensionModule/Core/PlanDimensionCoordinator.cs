using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Services;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger logger)
{
    private static readonly BuiltInCategory[] _collectCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public DimensionResult Execute(ViewPlan view)
    {
        Document doc = view.Document;

        logger.LogInformation("=== Auto Dimension: поиск периметра для {View}, уровень={Level} ===", view.Name, view.GenLevel?.Name);

        IList<Element> collected = ViewHelper.CollectVisibleElements(doc, view, _collectCategories);
        PerimeterFindResult perimeterFindResult = PerimeterElementFinder.FindPerimeterElements(collected, logger);
        List<Element> perimeter = perimeterFindResult.Elements;

        if (perimeter.Count == 0)
        {
            return DimensionResult.Failure("Наружные элементы периметра не найдены.");
        }

        new UIDocument(doc).Selection.SetElementIds([.. perimeter.Select(e => e.Id)]);

        logger.LogInformation("=== Auto Dimension итог: выделено элементов периметра={Count} ===", perimeter.Count);

        return DimensionResult.Success();
    }
}
