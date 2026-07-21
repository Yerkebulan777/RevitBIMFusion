using Autodesk.Revit.UI;
using DimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>
/// Расставляет размеры (оси + стены) на активном виде плана.
/// </summary>
public sealed class AutoDimensiondHandler(ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is not null && uidoc.Document is { IsValidObject: true })
        {
            var coordinator = new PlanDimensionCoordinator(logger);

            message = $@"Active view is {uidoc.ActiveView?.Name}";

            if (uidoc.ActiveView is ViewPlan viewPlan)
            {
                coordinator.Execute(viewPlan);
                return Result.Succeeded;
            }

            logger.LogWarning(message);
            return Result.Failed;

        }

        message = "No active document.";
        logger.LogWarning(message);
        return Result.Failed;
    }



}
