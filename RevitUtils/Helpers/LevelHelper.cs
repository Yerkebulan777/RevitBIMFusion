using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;

namespace RevitUtils.Helpers;

public static class LevelHelper
{
    /// <summary>Возвращает уровни ниже указанной отметки (метры), отсортированные по высоте.</summary>
    public static List<Level> GetSortedLevels(Document doc, double elevationLimitMeters = 100)
    {
        FilterNumericLess evaluator = new();
        ParameterValueProvider provider = new(new ElementId(BuiltInParameter.LEVEL_ELEV));
        double maximum = UnitManager.MmToFoot(elevationLimitMeters * 1000);
        FilterDoubleRule rule = new(provider, evaluator, maximum, 5E-3);

        return [.. doc.CollectElements().OfClass(typeof(Level))
            .WherePasses(new ElementParameterFilter(rule)).Cast<Level>()
            .OrderBy(x => x.ProjectElevation)];
    }

    /// <summary>Возвращает базовый уровень (отметка около 0.000).</summary>
    public static Level GetBaseLevel(Document doc)
    {
        const double epsilon = 1E-3;
        double tolerance = UnitManager.MmToFoot(1000);
        ParameterValueProvider provider = new(new ElementId(BuiltInParameter.LEVEL_ELEV));

        FilterNumericGreaterOrEqual greaterEvaluator = new();
        FilterDoubleRule lowerRule = new(provider, greaterEvaluator, -tolerance, epsilon);
        ElementParameterFilter lowerFilter = new(lowerRule);

        FilterNumericLessOrEqual lessEvaluator = new();
        FilterDoubleRule upperRule = new(provider, lessEvaluator, tolerance, epsilon);
        ElementParameterFilter upperFilter = new(upperRule);

        LogicalAndFilter rangeFilter = new(lowerFilter, upperFilter);

        List<Level> levels = [.. doc.CollectElements().OfClass(typeof(Level)).WherePasses(rangeFilter).Cast<Level>()];

        return levels.Count > 0
            ? levels.OrderBy(l => Math.Abs(l.ProjectElevation)).First()
            : throw new InvalidOperationException("Base level not found!");
    }

    public static Level? FindLevelByElevation(IEnumerable<Level> levels, double elevation, double toleranceMm = 1)
    {
        double tolerance = UnitManager.MmToFoot(toleranceMm);

        return levels.FirstOrDefault(level => Math.Abs(level.Elevation - elevation) <= tolerance);
    }

    /// <summary>Возвращает отметку секущей Cut Plane плана.</summary>
    public static double GetCutPlaneElevation(ViewPlan view)
    {
        PlanViewRange range = view.GetViewRange();
        double offset = range.GetOffset(PlanViewPlane.CutPlane);
        return view.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level level
            ? level.ProjectElevation + offset
            : (view.GenLevel?.ProjectElevation ?? view.Origin.Z) + offset;
    }

    public static void RenameLevel(Level level, ISet<string> usedNames, int floorNumber, string nameSuffix = "Уровень")
    {
        string? currentName = level.Name;

        if (!string.IsNullOrWhiteSpace(currentName))
        {
            _ = usedNames.Remove(currentName);
        }

        string newName = GetUniqueLevelName(usedNames, floorNumber, nameSuffix);

        if (!string.Equals(level.Name, newName, StringComparison.OrdinalIgnoreCase))
        {
            level.Name = newName;
        }
    }

    public static string GetUniqueLevelName(ISet<string> usedNames, int floorNumber, string nameSuffix = "Уровень")
    {
        string baseNumber = floorNumber.ToString("D2");
        string baseName = $"{baseNumber} {nameSuffix}";

        if (!usedNames.Contains(baseName))
        {
            _ = usedNames.Add(baseName);
            return baseName;
        }

        int suffix = 1;
        string name;

        do
        {
            name = $"{baseNumber}.{suffix} {nameSuffix}";
            suffix++;
        }
        while (usedNames.Contains(name));

        _ = usedNames.Add(name);

        return name;
    }
}
