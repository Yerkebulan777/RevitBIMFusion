using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Pipeline;
using AutoDimensionModule.Ui;
using CommonUtils.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

public sealed class AutoDimensionHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "Откройте проект Revit.";
            return Result.Failed;
        }

        View? view = uidoc.ActiveView;
        string? validation = view is null ? "Откройте план этажа." : DimensionBatch.GetViewValidationError(view);
        if (validation is not null)
        {
            message = validation;
            return Result.Failed;
        }
        if (view is ViewPlan viewPlan)
        {
            message = string.Empty;

            LogManager.Initialize(uidoc.Document.Title, "DIM");
            DimensionResult result = PlanDimensionCoordinator.DimensionPlanView(viewPlan);

            if (result.IsSuccess)
            {
                if (!result.IsComplete && !string.IsNullOrEmpty(result.Message))
                {
                    TaskDialog.Show("Построение размеров", result.Message);
                }

                return Result.Succeeded;
            }

            message = result.Message;
            return Result.Failed;
        }

        message = "Откройте план этажа.";
        return Result.Failed;
    }
}

public sealed class AutoDimensionSettingsHandler : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);
        var window = new DimensionSettingsWindow(uidoc?.Document, uidoc?.ActiveView);
        _ = new WindowInteropHelper(window) { Owner = commandData.Application.MainWindowHandle };
        bool saved = window.ShowDialog() == true;
        message = string.Empty;
        if (!saved)
        {
            return Result.Cancelled;
        }

        if (uidoc?.ActiveView is View view)
        {
            return DimStyleToggle.ApplySavedVisibility(uidoc.Document, view, window.DimensionsVisible, out message);
        }

        return Result.Succeeded;
    }
}
