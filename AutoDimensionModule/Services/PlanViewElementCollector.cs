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
        // Снимок исходного состояния вида: видимость категорий нужна только для
        // надёжного сбора периметра. После коллекции откатываем — геометрия,
        // границы помещений и размеры работают с моделью, а не с VG вида.
        bool cropBoxWasActive = view.CropBoxActive;
        ElementId templateId = view.ViewTemplateId;
        var hiddenCategories = new List<ElementId>();
        foreach (BuiltInCategory category in _categories)
        {
            ElementId categoryId = category.ToElementId();
            if (view.CanCategoryBeHidden(categoryId) && view.GetCategoryHidden(categoryId))
            {
                hiddenCategories.Add(categoryId);
            }
        }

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

            foreach (ElementId categoryId in hiddenCategories)
            {
                view.SetCategoryHidden(categoryId, false);
                logger?.LogDebug("Category unhidden in view {ViewName}", view.Name);
            }
        }, logger);

        IList<Element> collected = doc.CollectElements(view.Id)
            .WherePasses(new ElementMulticategoryFilter([.. _categories]))
            .ToElements();

        // Откат к исходному состоянию — видимость/кроп/шаблон больше не нужны.
        TransactionHelper.CreateTransaction(doc, "Restore view after auto-dimension", () =>
        {
            foreach (ElementId categoryId in hiddenCategories)
            {
                view.SetCategoryHidden(categoryId, true);
            }

            if (templateId != ElementId.InvalidElementId)
            {
                view.ViewTemplateId = templateId;
            }

            if (cropBoxWasActive && !view.CropBoxActive)
            {
                view.CropBoxActive = true;
            }
        }, logger);

        return collected;
    }
}
