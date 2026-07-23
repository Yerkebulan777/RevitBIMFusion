using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;

namespace DimensionModule.Services;

/// <summary>Собирает элементы периметра по активному виду (включая скрытые на виде): стены, колонны, каркас, room separation.</summary>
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
        ElementMulticategoryFilter catFilter = new([.. _categories]);
        return doc.CollectElements(view.Id).WherePasses(catFilter);
    }



}
