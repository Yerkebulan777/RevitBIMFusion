using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class MassVisibility
{
    public static void EnableMassVisibility(View view, ILogger? logger = null)
    {
        using Transaction visibilityTrans = new(view.Document, "Enable Mass Visibility");
        _ = visibilityTrans.Start();
        _ = EnableMassVisibilityOnView(view, logger);
        _ = visibilityTrans.Commit();
    }

    private static bool EnableMassVisibilityOnView(View view, ILogger? logger = null)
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

            modified |= ViewHelper.SetCategoryVisibleSafe(view, BuiltInCategory.OST_Mass, logger);
            modified |= ViewHelper.SetCategoryVisibleSafe(view, BuiltInCategory.OST_MassFloor, logger);

            return modified;
        }

        logger?.LogDebug("View type {ViewType} does not support mass visibility.", view.GetType().Name);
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
