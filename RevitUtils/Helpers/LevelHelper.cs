using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class LevelHelper
{
    /// <summary>Возвращает отметку секущей Cut Plane плана.</summary>
    public static double GetCutPlaneElevation(ViewPlan view)
    {
        PlanViewRange range = view.GetViewRange();
        double offset = range.GetOffset(PlanViewPlane.CutPlane);
        return view.Document.GetElement(range.GetLevelId(PlanViewPlane.CutPlane)) is Level level
            ? level.ProjectElevation + offset
            : (view.GenLevel?.ProjectElevation ?? view.Origin.Z) + offset;
    }
}
