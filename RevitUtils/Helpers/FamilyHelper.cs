using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;


namespace RevitUtils.Helpers;

public static class FamilyHelper
{
    public static Family? FindFamily(Document document, string name)
    {
        using FilteredElementCollector collector = document.CollectElements().OfClass<Family>();
        return collector.Cast<Family>().FirstOrDefault(family => family.Name == name);
    }

    public static IEnumerable<FamilySymbol> GetSymbols(Family family)
    {
        Document document = family.Document;
        return family.GetFamilySymbolIds().Select(id => id.ToElement<FamilySymbol>(document)!);
    }

    public static List<FamilyInstance> GetNestedFamilies(Document doc, FamilyInstance parent, ILogger? logger = null)
    {
        List<FamilyInstance> nestedInstances = [];

        try
        {
            foreach (ElementId id in parent.GetSubComponentIds())
            {
                Element nestedElement = doc.GetElement(id);

                if (nestedElement is FamilyInstance nested && nested.IsValidObject)
                {
                    nestedInstances.Add(nested);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "Error getting nested families for parent {ParentId}", parent.Id);
        }

        return nestedInstances;
    }

#if !REVIT2019
    public static FamilyParameter CreateParameter(FamilyManager familyManager, string paramName, ForgeTypeId specTypeId, ForgeTypeId groupTypeId, bool isInstance, double? value = null)
    {
        FamilyParameter? parameter = familyManager.get_Parameter(paramName);

        parameter ??= familyManager.AddParameter(paramName, groupTypeId, specTypeId, isInstance);

        if (value.HasValue)
        {
            if (familyManager.CurrentType is null)
            {
                _ = familyManager.NewType("Default");
            }

            familyManager.Set(parameter, value.Value);
        }

        return parameter;
    }
#endif



}
