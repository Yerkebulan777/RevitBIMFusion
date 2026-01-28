using Autodesk.Revit.DB;
using RevitUtils.Helpers;
using System.Diagnostics;

namespace SiteLayout.Services;

public static class MassVisibilityService
{
    public static void EnableMassVisibility(Document doc, View view)
    {
        using Transaction visibilityTrans = new(doc, "Enable Mass Visibility");
        _ = visibilityTrans.Start();
        _ = EnableMassVisibilityOnView(view);
        _ = visibilityTrans.Commit();
    }

    private static bool EnableMassVisibilityOnView(View view)
    {
        if (view is not View3D and not ViewPlan)
        {
            Debug.WriteLine($"View type {view.GetType().Name} does not support mass visibility.");
            return false;
        }

        Document doc = view.Document;
        bool modified = false;

        if (doc.MassDisplayTemporaryOverride != MassDisplayTemporaryOverrideType.ShowMassByViewSettings)
        {
            doc.MassDisplayTemporaryOverride = MassDisplayTemporaryOverrideType.ShowMassByViewSettings;
            modified = true;
        }

        Parameter showMassParam = view.get_Parameter(BuiltInParameter.VIEW_SHOW_MASSING);

        if (showMassParam is { IsReadOnly: false, HasValue: true })
        {
            int currentValue = showMassParam.AsInteger();

            if (currentValue != 1)
            {
                modified = showMassParam.Set(1);
            }
        }

        modified |= RevitViewHelper.SetCategoryVisibleSafe(view, BuiltInCategory.OST_Mass);
        modified |= RevitViewHelper.SetCategoryVisibleSafe(view, BuiltInCategory.OST_MassFloor);

        return modified;
    }
}
