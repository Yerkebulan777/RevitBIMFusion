using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Сбор элементов периметра по активному виду, включая скрытые.</summary>
public static class PlanViewElementCollector
{
    private static readonly IReadOnlyList<BuiltInCategory> _categories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    /// <summary>Подготовка вида (crop, шаблон, видимость) и сбор по категориям модуля.</summary>
    public static FilteredElementCollector CollectAndPrepare(Document doc, ViewPlan view, ILogger? logger = null)
    {
        _ = TransactionHelper.CreateTransaction(doc, "Prepare view for auto-dimension", () =>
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

        ElementMulticategoryFilter catFilter = new([.. _categories]);
        return doc.CollectElements(view.Id).WherePasses(catFilter);
    }

    /// <summary>Сбор по виду без подготовки (если подготовка уже сделана).</summary>
    public static FilteredElementCollector Collect(Document doc, ViewPlan view)
    {
        ElementMulticategoryFilter catFilter = new([.. _categories]);
        return doc.CollectElements(view.Id).WherePasses(catFilter);
    }
}
