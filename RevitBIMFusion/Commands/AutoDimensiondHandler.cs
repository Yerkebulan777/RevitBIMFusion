using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>
/// Расставляет размеры (оси + стены) на активном виде плана.
/// </summary>
public sealed class AutoDimensiondHandler(PlanDimensionCoordinator coordinator, ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is not null && uidoc.Document is { IsValidObject: true })
        {
            if (uidoc.ActiveView is ViewPlan viewPlan)
            {
                message = "Auto-dimensioning completed successfully.";
                coordinator.Execute(viewPlan);
                return Result.Succeeded;
            }
            else
            {
                message = "Active view is not a Floor Plan.";
                logger.LogWarning(message);
                return Result.Failed;
            }
        }

        message = "No active document.";
        logger.LogWarning(message);
        return Result.Failed;
    }



}
