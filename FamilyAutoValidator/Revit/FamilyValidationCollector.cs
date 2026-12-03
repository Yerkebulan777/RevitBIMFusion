using Autodesk.Revit.DB;
using FamilyAutoValidator.Core;
using Newtonsoft.Json;

namespace FamilyAutoValidator.Revit;

/// <summary>
/// Сбор данных для валидации: размещённые индивидуальные семейства и системные типоразмеры.
/// Фильтры перенесены один в один из ValidateViewModel конструктора плагина — они определяют состав запроса на сервер.
/// </summary>
public static class FamilyValidationCollector
{
    private static readonly BuiltInCategory[] SystemCategories =
    [
        BuiltInCategory.OST_Walls,
        BuiltInCategory.OST_DuctCurves,
        BuiltInCategory.OST_FlexPipeCurves,
        BuiltInCategory.OST_CurtainWallMullions,
        BuiltInCategory.OST_CableTray,
        BuiltInCategory.OST_Roofs,
        BuiltInCategory.OST_Stairs,
        BuiltInCategory.OST_Ramps,
        BuiltInCategory.OST_CurtainWallPanels,
        BuiltInCategory.OST_Ceilings,
        BuiltInCategory.OST_PipeCurves,
        BuiltInCategory.OST_StructuralFoundation,
        BuiltInCategory.OST_FlexDuctCurves,
        BuiltInCategory.OST_Floors,
    ];

    private static readonly FamilyNameByName Comparer = new();

    public static FmCollectedFamilies Collect(Document doc)
    {
        // 1. Размещённые индивидуальные семейства.
        List<Family> placed = [.. new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.INVALID)
            .OfClass(typeof(FamilyInstance))
            .WhereElementIsNotElementType()
            .Where(c => c.CreatedPhaseId != ElementId.InvalidElementId)
            .Where(c => c.IsValidObject)
            .Where(c => !string.IsNullOrEmpty(c.Name) && c.DemolishedPhaseId == ElementId.InvalidElementId && !string.IsNullOrEmpty(c.Category?.Name))
            .Cast<FamilyInstance>()
            .Where(e => e.SuperComponent is null && e.Category.CategoryType == CategoryType.Model && !e.Symbol.Family.IsInPlace)
            .Select(e => e.Symbol.Family)];

        List<Family> distinct = placed.Distinct(Comparer).ToList();

        // 2. Все созданные пользователем редактируемые семейства — уходят серверу как all_families.
        List<string> allFamilies = [.. new FilteredElementCollector(doc)
            .OfCategory(BuiltInCategory.INVALID)
            .OfClass(typeof(Family))
            .Cast<Family>()
            .Where(family => family.IsUserCreated && family.IsEditable)
            .Select(family => family.Name)];

        var entries = new List<FmFamilyEntry>();
        foreach (Family family in distinct)
        {
            if (!family.IsEditable)
            {
                continue;
            }

            List<ElementId> instanceIds = [.. new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.INVALID)
                .OfClass(typeof(FamilyInstance))
                .WhereElementIsNotElementType()
                .Cast<FamilyInstance>()
                .Where(e => e.Symbol.Family.Id == family.Id)
                .Select(e => e.Id)];

            var entry = new FmFamilyEntry
            {
                FamilyName = family.Name,
                RevitCategoryName = family.FamilyCategory.Name,
                CountOfElement = placed.Count(placedFamily => placedFamily.Id == family.Id),
            };
            FamilyRegistrationReader.Read(family, entry);
            entry.Types = CollectFamilyTypes(doc, family, instanceIds, entry.TypeData);
            entries.Add(entry);
        }

        CollectSystemTypes(doc, entries);
        return new FmCollectedFamilies(entries, allFamilies);
    }

    private static List<FmFamilyEntry> CollectSystemTypes(Document doc, List<FmFamilyEntry> entries)
    {
        var instances = new List<Element>();
        var types = new List<Element>();
        foreach (BuiltInCategory category in SystemCategories)
        {
            instances.AddRange(new FilteredElementCollector(doc)
                .OfCategory(category)
                .WhereElementIsNotElementType()
                .Where(x => !string.IsNullOrEmpty(x?.Name) && !string.IsNullOrEmpty(x?.Category?.Name))
                .Where(c => c.CreatedPhaseId != ElementId.InvalidElementId)
                .Where(c => c.IsValidObject));

            types.AddRange(new FilteredElementCollector(doc)
                .OfCategory(category)
                .WhereElementIsElementType()
                .Where(c => !string.IsNullOrEmpty(c.Name) && c.DemolishedPhaseId == ElementId.InvalidElementId && !string.IsNullOrEmpty(c.Category?.Name)));
        }

        // Порт alive: ещё раз отфильтрованы по имени, сносу и категории.
        List<Element> alive = instances
            .Where(c => !string.IsNullOrEmpty(c.Name) && c.DemolishedPhaseId == ElementId.InvalidElementId && !string.IsNullOrEmpty(c.Category?.Name))
            .ToList();

        var addedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (IGrouping<string, Element> group in alive.GroupBy(x => x.Name))
        {
            Element? type = types.FirstOrDefault(s => s.Name == group.First().Name);
            if (type is null || !addedNames.Add(group.Key))
            {
                continue;
            }

            var entry = new FmFamilyEntry
            {
                FamilyName = type.Name,
                RevitCategoryName = type.Category.Name,
                IsTypeSize = true,
                CountOfElement = alive.Count(instance => instance.Name == type.Name),
            };
            entry.Types.Add(BuildSystemType(type, entry.CountOfElement));
            entries.Add(entry);
        }

        return entries;
    }

    /// <summary>Типоразмеры семейства через EditFamily: только размещённые в модели, со всеми параметрами (порт GetFamilyTypes).</summary>
    private static List<FmTypeSize> CollectFamilyTypes(Document doc, Family family, List<ElementId> instanceIds, string? typeData)
    {
        List<FmTypeRegistration>? registrations = ParseRegistrations(typeData);
        Document familyDoc = doc.EditFamily(family);
        FamilyManager familyManager = familyDoc.FamilyManager;
        List<FamilyParameter> parameters = [.. familyManager.GetParameters()];
        List<FamilyType> types = [.. familyManager.Types.Cast<FamilyType>()];
        var result = new List<FmTypeSize>();

        foreach (string typeName in GetUsedTypeNames(family, types, doc))
        {
            FamilyType type = types.First(x => x.Name == typeName);
            FmTypeRegistration? registration = registrations?.FirstOrDefault(x => x.Name == type.Name);
            List<FmParameter> parameterList = parameters
                .Select(parameter => new FmParameter
                {
                    Name = parameter.Definition.Name,
                    TypeOrInst = parameter.IsInstance,
                    ParameterValue = FmParameterText.FromFamilyParameter(familyDoc, type, parameter),
                })
                .ToList();
            result.Add(new FmTypeSize
            {
                Name = type.Name,
                TypeGuid = registration?.Guid,
                TypeVersion = registration?.Version,
                ParamsList = parameterList,
                InstanceCount = instanceIds.Count(id => TypeNameOf(doc, id) == type.Name),
            });
        }

        familyDoc.Close(false);
        return result;
    }

    /// <summary>Только типоразмеры, размещённые в модели; если ни один — все (порт GetOnlyUsedTypes).</summary>
    private static List<string> GetUsedTypeNames(Family family, List<FamilyType> types, Document doc)
    {
        ISet<ElementId> symbolIds = family.GetFamilySymbolIds();
        HashSet<string> usedTypeNames = new(
            new FilteredElementCollector(doc)
                .WhereElementIsNotElementType()
                .Where(x => symbolIds.Contains(x.GetTypeId()))
                .Select(x => x.Name),
            StringComparer.Ordinal);
        List<string> allTypeNames = types.Select(type => type.Name).ToList();
        List<string> used = allTypeNames.FindAll(usedTypeNames.Contains);
        return used.Count > 0 || symbolIds.Count == 0 ? used : allTypeNames;
    }

    private static FmTypeSize BuildSystemType(Element type, int instanceCount)
    {
        var typeSize = new FmTypeSize
        {
            Name = type.Name,
            InstanceCount = instanceCount,
            ParamsList = [],
        };
        foreach (Parameter parameter in type.Parameters)
        {
            typeSize.ParamsList.Add(new FmParameter
            {
                Name = parameter.Definition.Name,
                ParameterValue = FmParameterText.FromParameter(type.Document, parameter),
            });
        }

        return typeSize;
    }

    private static string? TypeNameOf(Document doc, ElementId instanceId)
    {
        return doc.GetElement(doc.GetElement(instanceId).GetTypeId())?.Name;
    }

    private static List<FmTypeRegistration>? ParseRegistrations(string? typeData)
    {
        if (typeData is null or "")
        {
            return null;
        }

        try
        {
            return JsonConvert.DeserializeObject<List<FmTypeRegistration>>(typeData);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class FamilyNameByName : IEqualityComparer<Family>
    {
        public bool Equals(Family? x, Family? y)
        {
            if (ReferenceEquals(x, y))
            {
                return true;
            }

            return x is not null && y is not null && x.Name == y.Name;
        }

        public int GetHashCode(Family family) => family.Name.GetHashCode();
    }
}
