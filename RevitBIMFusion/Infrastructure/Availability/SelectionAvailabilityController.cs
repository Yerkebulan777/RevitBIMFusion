using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды при наличии выбранных элементов.
/// Команда доступна только когда выбран хотя бы один элемент.
/// </summary>
public class SelectionAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        UIDocument? uiDocument = applicationData.ActiveUIDocument;

        if (uiDocument is null)
            return false;

        return uiDocument.Selection.GetElementIds().Count > 0;
    }
}
