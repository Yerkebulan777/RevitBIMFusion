using Autodesk.Revit.DB;

namespace SiteLayout.Helpers;

public static class MassCategoryHelper
{
    public static bool IsMassCategory(ElementId? categoryId)
    {
        if (categoryId is null)
        {
            return false;
        }

        return categoryId == new ElementId(BuiltInCategory.OST_Mass) ||
               categoryId == new ElementId(BuiltInCategory.OST_MassForm);
    }

    public static bool IsMassInstance(Element? element, out FamilyInstance? mass)
    {
        mass = null;

        if (element is FamilyInstance familyInstance)
        {
            Category? category = familyInstance.Category;

            if (category is not null && IsMassCategory(category.Id))
            {
                mass = familyInstance;
                return true;
            }
        }

        return false;
    }
}
