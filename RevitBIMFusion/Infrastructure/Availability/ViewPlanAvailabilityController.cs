using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только на плане.
/// Команда доступна только когда активный вид является планом (этажа, потолка, зоны и т.д.).
/// </summary>
public class ViewPlanAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return applicationData.ActiveUIDocument?.ActiveView is ViewPlan;
    }
}
