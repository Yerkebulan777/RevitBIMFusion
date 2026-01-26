using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды на графических видах.
/// Команда доступна на планах, 3D видах и разрезах/фасадах.
/// </summary>
public class GraphicalViewAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        View? activeView = applicationData.ActiveUIDocument?.ActiveView;

        if (activeView is null)
            return false;

        return activeView is ViewPlan or View3D or ViewSection;
    }
}
