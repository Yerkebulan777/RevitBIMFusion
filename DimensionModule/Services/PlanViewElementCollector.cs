using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;

namespace DimensionModule.Services;

/// <summary>Собирает элементы периметра уровня вида (включая скрытые на виде): стены, колонны, каркас, room separation.</summary>
public static class PlanViewElementCollector
{
    public static readonly IReadOnlyList<BuiltInCategory> _categories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_StructuralColumns,
        BuiltInCategory.OST_StructuralFraming,
        BuiltInCategory.OST_RoomSeparationLines,
    ];

    public static FilteredElementCollector Collect(Document doc, ViewPlan view)
    {
        if (view.GenLevel is Level level)
        {
            var viewFilter = new ElementLevelFilter(level.Id);
            ElementMulticategoryFilter catFilter = new([.. _categories]);
            FilteredElementCollector result = doc.CollectElements(view.Id).WherePasses(new LogicalAndFilter(catFilter, viewFilter));
            return result;
        }

        throw new InvalidOperationException($"View '{view.Name}' has no GenLevel — no elements collected");
    }



}
