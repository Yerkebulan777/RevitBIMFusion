using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только в спецификации.
/// Команда доступна только когда активный вид является спецификацией.
/// </summary>
public class ViewScheduleAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return applicationData.ActiveUIDocument?.ActiveView is ViewSchedule;
    }
}
