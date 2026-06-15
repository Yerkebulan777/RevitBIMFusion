using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;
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
            return doc.CollectElements().OfCategory(bic).OfClass(revitClass).WherePasses(filter).ToElements();
        }


        /// <summary>
        /// Информация о коллекторе с применением фильтров
        /// </summary>
        public static (FilteredElementCollector, string) DiagnoseWithFilters(Document doc, params ElementFilter[] filters)
        {
            StringBuilder builder = new();

            var collector = doc.CollectElements().WhereElementIsNotElementType();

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
            var collector = doc.CollectElements().OfClass<Family>();

            foreach (Family family in collector.OfType<Family>().Where(family => family.Name.Contains(familyName)))
            {
                foreach (ElementId symbolId in family.GetFamilySymbolIds())
                {
                    filters.Add(new FamilyInstanceFilter(doc, symbolId));
                }
            }

            LogicalOrFilter orFilter = new(filters);
            var instanceCollector = doc.CollectElements()
                .OfCategory(bic)
                .WherePasses(orFilter)
                .WhereElementIsViewIndependent();

            return instanceCollector;
        }

        /// <summary>
        /// Собирает элементы по категории и имени символа
        /// </summary>
        public static FilteredElementCollector CollectInstancesBySymbolName(Document doc, BuiltInCategory bic, string symbolName)
        {
            ElementId typeNameParamId = new(BuiltInParameter.ALL_MODEL_TYPE_NAME);
            ElementId familyNameParamId = new(BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM);

            // В R19 overload без bool caseSensitive не существует, в R23+ — наоборот.
            FilterRule typeRule = ParameterFilterRuleFactory.CreateContainsRule(
                typeNameParamId,
                symbolName
#if REVIT2019
                , false
#endif
            );
            FilterRule symbolRule = ParameterFilterRuleFactory.CreateContainsRule(
                familyNameParamId,
                symbolName
#if REVIT2019
                , false
#endif
            );

            LogicalOrFilter logicOrFilter = new(new ElementParameterFilter(typeRule), new ElementParameterFilter(symbolRule));

            return doc.CollectElements().OfCategory(bic).WherePasses(logicOrFilter).WhereElementIsNotElementType();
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
        public static ICollection<ElementId> GetCADIds(Document doc)
        {
            ElementMulticlassFilter cadFilter = new([typeof(CADLinkType), typeof(ImportInstance)]);
            return doc.CollectElements().WherePasses(cadFilter).ToElementIds();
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
