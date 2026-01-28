using Autodesk.Revit.DB;
using System.Text.RegularExpressions;

namespace RevitUtils.Helpers
{
    public static class LevelHelper
    {
        private static readonly Regex LevelNameRegex = new(@"^(?:Уровень|Level)\s*(\d+)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<Level> GetAllLevels(Document doc)
        {
            return [.. new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()];
        }


        /// <summary>
        /// Получает список уровней, которые имеют высоту меньше заданного максимума
        /// </summary>
        public static List<Level> GetSortedLevels(Document doc, double elevationLimitMeters = 100)
        {
            FilterNumericLess evaluator = new();
            ParameterValueProvider provider = new(new ElementId(BuiltInParameter.LEVEL_ELEV));
            double maximum = UnitManager.MmToFoot(elevationLimitMeters * 1000);
            FilterDoubleRule rule = new(provider, evaluator, maximum, 5E-3);

            return [.. new FilteredElementCollector(doc).OfClass(typeof(Level))
                .WherePasses(new ElementParameterFilter(rule)).Cast<Level>()
                .OrderBy(x => x.ProjectElevation)];
        }

        /// <summary>
        /// Получает базовый уровень (отметка 0.000)
        /// </summary>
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

            List<Level> levels = [.. new FilteredElementCollector(doc).OfClass(typeof(Level)).WherePasses(rangeFilter).Cast<Level>()];

            if (levels.Count > 0)
            {
                Console.WriteLine($"Found {levels.Count} levels.");
                return levels.OrderBy(l => Math.Abs(l.ProjectElevation)).FirstOrDefault();
            }

            throw new InvalidOperationException("Base level not found!");
        }

        public static Level? FindZeroLevel(IEnumerable<Level> levels)
        {
            double tolerance = UnitManager.MmToFoot(5);

            return levels.FirstOrDefault(level => Math.Abs(level.Elevation) <= tolerance);
        }

        public static int DeleteUserLevelsExceptZero(Document doc, ElementId? zeroLevelId, ElementId? massLevelId, double toleranceMm = 1)
        {
            double tolerance = UnitManager.MmToFoot(toleranceMm);
            List<ElementId> toDelete = [];

            foreach (Level level in new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>())
            {
                if ((zeroLevelId is not null && level.Id == zeroLevelId) || (massLevelId is not null && level.Id == massLevelId))
                {
                    continue;
                }

                if (Math.Abs(level.Elevation) <= tolerance)
                {
                    continue;
                }

                toDelete.Add(level.Id);
            }

            if (toDelete.Count > 0)
            {
                _ = doc.Delete(toDelete);
            }

            return toDelete.Count;
        }

        public static Level? FindLevelByElevation(IEnumerable<Level> levels, double elevation, double toleranceMm = 1)
        {
            double tolerance = UnitManager.MmToFoot(toleranceMm);

            return levels.FirstOrDefault(level => Math.Abs(level.Elevation - elevation) <= tolerance);
        }

        public static int GetStartingLevelIndex(Level? zeroLevel)
        {
            if (zeroLevel is not null)
            {
                Match match = LevelNameRegex.Match(zeroLevel.Name);

                if (match.Success && int.TryParse(match.Groups[1].Value, out int index))
                {
                    return index + 1;
                }
            }

            return 1;
        }

        public static string GetUniqueLevelName(ISet<string> usedNames, int startingIndex, string namePrefix = "Уровень")
        {
            int index = startingIndex;
            string name;

            do
            {
                name = $"{namePrefix} {index}";
                index++;
            }
            while (usedNames.Contains(name));

            _ = usedNames.Add(name);

            return name;
        }



    }
}
