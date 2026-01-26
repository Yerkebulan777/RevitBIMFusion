using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только при открытом документе семейства.
/// Команда недоступна, если нет документа или открыт проект.
/// </summary>
public class FamilyAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        Document? document = applicationData.ActiveUIDocument?.Document;

        return document is not null && document.IsFamilyDocument;
    }
}
