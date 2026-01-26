using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только на разрезе.
/// Команда доступна только когда активный вид является разрезом или фасадом.
/// </summary>
public class ViewSectionAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return applicationData.ActiveUIDocument?.ActiveView is ViewSection;
    }
}
