using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только при открытом документе проекта.
/// Команда недоступна, если нет документа или открыто семейство.
/// </summary>
public class ProjectAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        Document? document = applicationData.ActiveUIDocument?.Document;

        if (document is null)
            return false;

        return !document.IsFamilyDocument;
    }
}
