using Autodesk.Revit.DB;
using ElementInfoModule.Core;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ElementInfoModule.Services;

public static class ElementInfoReader
{
    public static IReadOnlyList<ElementInfoRecord> Read(Document document, IEnumerable<ElementId> ids)
    {
        var records = new List<ElementInfoRecord>();

        foreach (ElementId id in ids)
        {
            Element? element = id.ToElement<Element>(document);
            if (element is null || !IsGeometricInstance(element))
            {
                continue;
            }

            records.Add(Create(element));
        }

        return records;
    }

    private static bool IsGeometricInstance(Element element)
    {
        if (element is ElementType or View)
        {
            return false;
        }

        Category? category = element.Category;
        if (category is null)
        {
            return false;
        }

        if (element is not CurveElement
            && category.CategoryType is not (CategoryType.Model or CategoryType.Annotation))
        {
            return false;
        }

        return element.Location is not null || element.get_BoundingBox(null) is not null;
    }

    private static ElementInfoRecord Create(Element element) =>
        new(element.GetType().Name, ElementIdHelper.GetRaw(element.Id));
}
