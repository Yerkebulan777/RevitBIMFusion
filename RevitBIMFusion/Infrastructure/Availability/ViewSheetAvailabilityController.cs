using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

/// <summary>
/// Контроллер доступности команды только на листе.
/// Команда доступна только когда активный вид является листом.
/// </summary>
public class ViewSheetAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        return applicationData.ActiveUIDocument?.ActiveView is ViewSheet;
    }
}
