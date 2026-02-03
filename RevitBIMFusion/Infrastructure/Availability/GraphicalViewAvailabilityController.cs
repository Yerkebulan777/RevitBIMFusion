using Autodesk.Revit.UI;

namespace RevitBIMFusion.Infrastructure.Availability;

public class GraphicalViewAvailabilityController : IExternalCommandAvailability
{
    public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
    {
        View? activeView = applicationData.ActiveUIDocument?.ActiveView;

        return activeView is not null and (ViewPlan or View3D or ViewSheet or ViewSchedule);
    }
}
