using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System.Diagnostics;

namespace RevitUtils.Helpers;

public static class MassVisibilityHelper
{
    public static void EnableMassVisibility(View view)
    {
        using Transaction visibilityTrans = new(view.Document, "Enable Mass Visibility");
        _ = visibilityTrans.Start();
        _ = EnableMassVisibilityOnView(view);
        _ = visibilityTrans.Commit();
    }

    private static bool EnableMassVisibilityOnView(View view)
    {
        if (view is View3D or ViewPlan)
        {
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

        Debug.WriteLine($"View type {view.GetType().Name} does not support mass visibility.");
        return false;
    }


    public static void PressShowMassButton(UIApplication uiapp)
    {
        RevitCommandId commandId = RevitCommandId.LookupCommandId("ID_SHOW_MASS_STANDARD");

        if (uiapp.CanPostCommand(commandId))
        {
            uiapp.PostCommand(commandId);
        }
    }



}
