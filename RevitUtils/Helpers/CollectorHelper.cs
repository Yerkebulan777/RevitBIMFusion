using Autodesk.Revit.DB;
using System.Text;
using Document = Autodesk.Revit.DB.Document;


namespace RevitUtils.Helpers
{
    public static class CollectorHelper
    {
        /// <summary>
        /// Получает элементы по категории и классу
        /// </summary>
        public static IList<Element> GetElements(Document doc, BuiltInCategory bic, Type revitClass, ElementFilter filter)
        {
            return new FilteredElementCollector(doc).OfCategory(bic).OfClass(revitClass).WherePasses(filter).ToElements();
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

            throw new InvalidOperationException("Base level not found");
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
        /// Информация о коллекторе с применением фильтров
        /// </summary>
        public static (FilteredElementCollector, string) DiagnoseWithFilters(Document doc, params ElementFilter[] filters)
        {
            StringBuilder builder = new();

            FilteredElementCollector collector = new FilteredElementCollector(doc).WhereElementIsNotElementType();

            _ = builder.AppendLine($"Initial elements...");

            foreach (ElementFilter filter in filters)
            {
                collector = collector.WherePasses(filter);
                _ = builder.AppendLine($"Filter: {filter.GetType().Name}");
                _ = builder.AppendLine($"Elements after filter: {collector.GetElementCount()}");
            }

            return (collector, builder.ToString());
        }

        /// <summary>
        /// Собирает элементы по категории и имени семейства
        /// </summary>
        public static FilteredElementCollector CollectInstancesByFamilyName(Document doc, BuiltInCategory bic, string familyName)
        {
            List<ElementFilter> filters = [new Autodesk.Revit.DB.Architecture.RoomFilter()];
            FilteredElementCollector collector = new FilteredElementCollector(doc).OfClass(typeof(Family));

            foreach (Family family in collector.OfType<Family>().Where(family => family.Name.Contains(familyName)))
            {
                foreach (ElementId symbolId in family.GetFamilySymbolIds())
                {
                    filters.Add(new FamilyInstanceFilter(doc, symbolId));
                }
            }

            LogicalOrFilter orFilter = new(filters);
            FilteredElementCollector instanceCollector = new(doc);
            instanceCollector = instanceCollector.OfCategory(bic);
            instanceCollector = instanceCollector.WherePasses(orFilter);
            instanceCollector = instanceCollector.WhereElementIsViewIndependent();

            return instanceCollector;
        }

        /// <summary>
        /// Собирает элементы по категории и имени символа
        /// </summary>
        public static FilteredElementCollector CollectInstancesBySymbolName(Document doc, BuiltInCategory bic, string symbolName)
        {
            ElementId typeNameParamId = new(BuiltInParameter.ALL_MODEL_TYPE_NAME);
            ElementId familyNameParamId = new(BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM);

            FilterRule typeRule = ParameterFilterRuleFactory.CreateContainsRule(typeNameParamId, symbolName);
            FilterRule symbolRule = ParameterFilterRuleFactory.CreateContainsRule(familyNameParamId, symbolName);

            LogicalOrFilter logicOrFilter = new(new ElementParameterFilter(typeRule), new ElementParameterFilter(symbolRule));

            return new FilteredElementCollector(doc).OfCategory(bic).WherePasses(logicOrFilter).WhereElementIsNotElementType();
        }

        /// <summary>
        /// Создает фильтр по конкретному параметру
        /// </summary>
        public static ElementParameterFilter BuildNumericParameterFilter(BuiltInParameter bip, FilterNumericRuleEvaluator evaluator, ElementId elemId)
        {
            ParameterValueProvider valueProvider = new(new ElementId(bip));
            FilterElementIdRule filterRule = new(valueProvider, evaluator, elemId);
            return new ElementParameterFilter(filterRule);
        }

        /// <summary>
        /// Получает коллекцию ElementId импортированных CAD
        /// </summary>
        public static ICollection<ElementId> GetCADIds(Document doс)
        {
            ElementMulticlassFilter cadFilter = new([typeof(CADLinkType), typeof(ImportInstance)]);
            return new FilteredElementCollector(doс).WherePasses(cadFilter).ToElementIds();
        }


        #region Extensions

        public static FilteredElementCollector WhereHasParameterValue(this FilteredElementCollector collector, Parameter parameter)
        {
            HasValueFilterRule rule = new(parameter.Id);
            ElementParameterFilter filter = new(rule);
            return collector.WherePasses(filter);
        }

        public static FilteredElementCollector ExcludeElements(this FilteredElementCollector collector, ICollection<ElementId> elementIds)
        {
            return elementIds?.Count > 0 ? collector.WherePasses(new ExclusionFilter(elementIds)) : collector;
        }

        public static FilteredElementCollector WhereHasParameter(this FilteredElementCollector collector, string parameterName)
        {
            SharedParameterApplicableRule rule = new(parameterName);
            ElementParameterFilter filter = new(rule);
            return collector.WherePasses(filter);
        }

        #endregion


    }
}
