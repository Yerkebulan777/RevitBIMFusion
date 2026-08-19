using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace ColumnDimensionModule.Services;

/// <summary>Фильтр выбора: только несущие колонны (категория «Несущие колонны»).</summary>
internal sealed class ColumnSelectionFilter : ISelectionFilter
{
    public bool AllowElement(Element element)
        => element is FamilyInstance
           && element.Category is not null
           // WHY: сравнение через == ElementId: IntegerValue удалён из Revit 2026 (64-битные id).
           && element.Category.Id == new ElementId(BuiltInCategory.OST_StructuralColumns);

    public bool AllowReference(Reference reference, XYZ position) => false;
}
