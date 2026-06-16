using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;


namespace RevitUtils.Helpers
{
    /// <summary>
    /// Статический класс для работы с вложенными семействами в редакторе семейств
    /// </summary>
    public static class FamilyHelper
    {
        /// <summary>
        /// Получает элемент-основу, в котором размещен экземпляр семейства
        /// </summary>
        /// <returns>Элемент-основа или null, если основа отсутствует</returns>
        public static Element? GetHost(FamilyInstance instance)
        {
            return instance?.Host;
        }

        /// <summary>
        /// Находит родительское семейство по экземпляру вложенного семейства
        /// </summary>
        public static Element? GetParentFamily(FamilyInstance nestedInstance)
        {
            return nestedInstance?.SuperComponent;
        }

        /// <summary>
        /// Получает все вложенные семействa из семейства
        /// </summary>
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
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "Error getting nested families for parent {ParentId}", parent.Id);
            }

            return nestedInstances;
        }

#if !REVIT2019
        /// <summary>
        /// Создает параметр семейства, если он отсутствует, и при необходимости задает значение.
        /// </summary>
        public static FamilyParameter CreateParameter(FamilyManager familyManager, string paramName, ForgeTypeId specTypeId, ForgeTypeId groupTypeId, bool isInstance, double? value = null)
        {
            FamilyParameter? parameter = familyManager.get_Parameter(paramName);

            if (parameter is null)
            {
                parameter = familyManager.AddParameter(paramName, groupTypeId, specTypeId, isInstance);
            }

            if (value.HasValue)
            {
                if (familyManager.CurrentType is null)
                {
                    familyManager.NewType("Default");
                }

                familyManager.Set(parameter, value.Value);
            }

            return parameter;
        }
#endif



    }
}
