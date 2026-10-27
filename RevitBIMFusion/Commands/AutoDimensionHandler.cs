using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using AutoDimensionModule.Ui;
using CommonUtils.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using System.Windows.Interop;

namespace RevitBIMFusion.Commands;

public sealed class AutoDimensionHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "ActiveUIDocument: null.";
            return Result.Failed;
        }

        View? view = uidoc.ActiveView;
        string? validation = view is null ? "ActiveView: null." : DimensionBatch.GetViewValidationError(view);
        if (validation is not null)
        {
            message = validation;
            return Result.Failed;
        }
        if (view is ViewPlan viewPlan)
        {
            message = "Floor Plan Discipline: Architectural, Orientation: Project North.";

            LogManager.Initialize(uidoc.Document.Title, "DIM");
            DimensionResult result = PlanDimensionCoordinator.DimensionPlanView(viewPlan);

            if (result.IsSuccess)
            {
                if (!result.IsComplete && !string.IsNullOrEmpty(result.Message))
                {
                    TaskDialog.Show("AUTODIM", result.Message);
                }

                return Result.Succeeded;
            }

            message = result.Message;
            return Result.Failed;
        }

        message = $"ActiveView: {view?.ViewType}";
        return Result.Failed;
    }
}

public sealed class AutoDimensionSettingsHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        var window = new DimensionSettingsWindow(uidoc?.Document);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        bool saved = window.ShowDialog() == true;
        message = string.Empty;
        if (!saved)
        {
            return Result.Cancelled;
        }

        if (uidoc?.ActiveView is View view)
        {
            return DimStyleToggle.ApplySavedVisibility(uidoc.Document, view, out message);
        }

        return Result.Succeeded;
    }
}
