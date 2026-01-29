using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;

namespace SiteLayout.Commands;

public class SiteLayoutSelectionFilter : ISelectionFilter
{
    public bool AllowElement(Element element)
    {
        if (element is null)
        {
            return false;
        }

        Category? category = element.Category;

        if (category is null)
        {
            return false;
        }

        ElementId categoryId = category.Id;

        // Линии модели
        if (categoryId == new ElementId(BuiltInCategory.OST_Lines))
        {
            return true;
        }

        // Семейства формы (Mass)
        return categoryId == new ElementId(BuiltInCategory.OST_Mass) || categoryId == new ElementId(BuiltInCategory.OST_MassForm);
    }

    public bool AllowReference(Reference reference, XYZ position)
    {
        return false;
    }
}
