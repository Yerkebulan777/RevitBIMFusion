using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class ElementTypeHelper
{
    public static void SetTypeName(this Element element, string newName)
    {
        Document doc = element.Document;
        ElementId typeId = element.GetTypeId();

        if (typeId == null || typeId == ElementId.InvalidElementId)
        {
            return;
        }

        Element elementType = doc.GetElement(typeId);

        if (elementType is ElementType currentType)
        {
            if (currentType.Name == newName)
            {
                return;
            }

            _ = TransactionHelper.CreateTransaction(doc, $"Переименование типа в {newName}", () => elementType.Name = newName);
        }
    }
}
