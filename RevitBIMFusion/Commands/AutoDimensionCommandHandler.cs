using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>Расставляет размеры (оси + стены) на активном виде плана.</summary>
public sealed class AutoDimensionCommandHandler(PlanDimensionCoordinator coordinator, ILogger<AutoDimensionCommandHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is null || uidoc.Document is not { IsValidObject: true })
        {
            message = "No active document.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        if (uidoc.ActiveView is not ViewPlan viewPlan)
        {
            message = "Active view is not a Floor Plan.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        var request = new DimensionRequest { UiDocument = uidoc, TargetView = viewPlan };
        DimensionResult result = coordinator.Execute(request);

        message = result.IsSuccess ? "Auto-dimension complete." : result.Message;
        return result.IsSuccess ? Result.Succeeded : Result.Failed;
    }
}
