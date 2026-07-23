using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Помощник для работы с типами элементов.</summary>
public static class ElementTypeHelper
{
    /// <summary>Устанавливает новое имя для типа элемента.</summary>
    public static void SetTypeName(this Element element, string newName)
    {
        Document doc = element.Document;
        ElementId typeId = element.GetTypeId();

        if (typeId == null || typeId == ElementId.InvalidElementId)
        {
            return; // Элемент не имеет типа (например, сам является типом)
        }

        Element elementType = doc.GetElement(typeId);

        if (elementType is ElementType currentType)
        {
            // Проверяем, не совпадает ли новое имя с текущим
            if (currentType.Name == newName)
            {
                return; // Имя уже совпадает, нет необходимости в изменениях
            }

            _ = TransactionHelper.CreateTransaction(doc, $"Переименование типа в {newName}", () => elementType.Name = newName);
        }
    }
}
