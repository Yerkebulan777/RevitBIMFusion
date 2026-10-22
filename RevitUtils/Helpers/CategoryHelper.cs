using Autodesk.Revit.DB;
using System.Text;

using Document = Autodesk.Revit.DB.Document;

namespace RevitUtils.Helpers;

public static class CategoryHelper
{
    public static FilteredElementCollector GetAnnotationCollector(FilteredElementCollector collector)
    {
        IList<BuiltInCategory> annotationCats = new[]
        {
            BuiltInCategory.OST_Lines,
            BuiltInCategory.OST_DetailComponents,
            BuiltInCategory.OST_GenericAnnotation,
            BuiltInCategory.OST_FilledRegion,
            BuiltInCategory.OST_Dimensions
        };

        ElementMulticategoryFilter categoryFilter = new(annotationCats);

        return collector.WherePasses(categoryFilter);
    }


    public static FilteredElementCollector GetStructuraCollector(FilteredElementCollector collector)
    {
        IList<BuiltInCategory> structuralBics = new[]
        {
            BuiltInCategory.OST_Walls,
            BuiltInCategory.OST_Floors,
            BuiltInCategory.OST_GenericModel,
            BuiltInCategory.OST_StructuralColumns,
            BuiltInCategory.OST_StructuralFraming,
            BuiltInCategory.OST_StructuralFoundation,
        };

        ElementMulticategoryFilter categoryFilter = new(structuralBics);

        return collector.WherePasses(categoryFilter);
    }


    public static (List<ElementId>, string) GetModelCategoryIds(Document doc)
    {
        StringBuilder builder = new();
        List<ElementId> categoryIds = new(100);

        _ = builder.AppendLine($"🔍 Get model categories...");

        foreach (ElementId catId in ParameterFilterUtilities.GetAllFilterableCategories())
        {
            var category = Category.GetCategory(doc, catId);

            if (category is not null && category.CategoryType == CategoryType.Model)
            {
                if (category.CanAddSubcategory && category.IsVisibleInUI)
                {
                    _ = builder.AppendLine($"✅ Model category: {category.Name}");
                    categoryIds.Add(catId);
                }
            }
        }

        _ = builder.AppendLine($"✅ Category Ids collected: {categoryIds.Count}\n");

        return (categoryIds, builder.ToString());
    }


}
