using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только на 3D виде.
/// Команда доступна только когда активный вид является 3D видом.
/// </summary>
public class View3DAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return applicationData.ActiveUIDocument?.ActiveView is View3D;
    }
}
