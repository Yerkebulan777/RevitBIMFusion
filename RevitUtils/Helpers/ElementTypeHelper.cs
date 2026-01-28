using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace RevitUtils.Helpers
{
    /// <summary>
    /// Вспомогательный класс для работы с типами элементов Revit.
    /// </summary>
    public static class ElementTypeHelper
    {
        /// <summary>
        /// Устанавливает новое имя для типа указанного элемента.
        /// </summary>
        /// <param name="element">Элемент, тип которого нужно переименовать.</param>
        /// <param name="newName">Новое имя для типа элемента.</param>
        public static void SetTypeName(this Element element, string newName)
        {
            Document doc = element.Document;
            ElementId typeId = element.GetTypeId();

            if (typeId == null || typeId == ElementId.InvalidElementId)
            {
                return; // Элемент не имеет типа (например, сам является типом)
            }

            ElementType elementType = doc.GetElement(typeId) as ElementType;

            if (elementType == null)
            {
                return; // Не удалось получить тип элемента
            }

            // Проверяем, не совпадает ли новое имя с текущим
            if (elementType.Name == newName)
            {
                return; // Имя уже совпадает, нет необходимости в изменениях
            }

            TransactionHelper.CreateTransaction(doc, $"Переименование типа в {newName}", () =>
            {
                elementType!.Name = newName;
            });
        }
    }
}
