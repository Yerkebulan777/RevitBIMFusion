using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PlanViewElementCollector
{
    private static readonly IReadOnlyList<BuiltInCategory> _categories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public static IList<Element> CollectAndPrepare(Document doc, ViewPlan view, ILogger? logger = null)
    {
        TransactionHelper.CreateTransaction(doc, "Prepare view for auto-dimension", () =>
        {
            if (view.CropBoxActive)
            {
                view.CropBoxActive = false;
                logger?.LogDebug("Crop box disabled on view {ViewName}", view.Name);
            }

            if (view.ViewTemplateId != ElementId.InvalidElementId)
            {
                view.ViewTemplateId = ElementId.InvalidElementId;
                logger?.LogDebug("View template removed from view {ViewName}", view.Name);
            }

            foreach (BuiltInCategory category in _categories)
            {
                var categoryId = category.ToElementId();
                if (view.CanCategoryBeHidden(categoryId) && view.GetCategoryHidden(categoryId))
                {
                    logger?.LogDebug("Category {Category} is hidden in view {ViewName}", category, view.Name);
                    view.SetCategoryHidden(categoryId, false);
                }
            }
        }, logger);

        return doc.CollectElements(view.Id).WherePasses(new ElementMulticategoryFilter([.. _categories])).ToElements();
    }
}
