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
        if (TransactionHelper.CanCreateTransaction(doc))
        {
            using Transaction trx = new(doc);

            _ = trx.Start("Temporarily expose view for auto-dimension");

            if (view.CropBoxActive)
            {
                view.CropBoxActive = false;
            }

            if (view.ViewTemplateId != ElementId.InvalidElementId)
            {
                view.ViewTemplateId = ElementId.InvalidElementId;
            }

            foreach (BuiltInCategory category in _categories)
            {
                var categoryId = category.ToElementId();

                if (view.CanCategoryBeHidden(categoryId) && view.GetCategoryHidden(categoryId))
                {
                    view.SetCategoryHidden(categoryId, false);
                }
            }

            doc.Regenerate();

            IList<Element> collected = doc.CollectElements(view.Id).WherePasses(new ElementMulticategoryFilter([.. _categories])).ToElements();

            _ = trx.RollBack();

            return collected;
        }

        return [];
    }


}
