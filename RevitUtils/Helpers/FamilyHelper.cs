using Autodesk.Revit.DB;
using System.Diagnostics;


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
        public static List<FamilyInstance> GetNestedFamilies(Document doc, FamilyInstance parent)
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
                Debug.WriteLine($"Error getting nested families: {ex.Message}");
            }

            return nestedInstances;
        }

        /// <summary>
        /// Создает параметр типа семейства, если он отсутствует.
        /// </summary>
        public static void CreateTypeParameter(FamilyManager familyManager, string paramName, ForgeTypeId specTypeId, ForgeTypeId groupTypeId)
        {
            FamilyParameter? existing = familyManager.get_Parameter(paramName);

            if (existing == null)
            {
                _ = familyManager.AddParameter(paramName, groupTypeId, specTypeId, isInstance: false);
            }
        }



    }
}