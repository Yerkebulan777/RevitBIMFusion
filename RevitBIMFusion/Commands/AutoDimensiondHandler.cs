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

        if (uidoc is null || uidoc.Document is not { IsValidObject: true })
        {
            message = "No active document.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        if (uidoc.ActiveView is not ViewPlan viewPlan)
        {
            message = $@"Active view is {uidoc.ActiveView?.Name}";
            logger.LogWarning(message);
            return Result.Failed;
        }

        var coordinator = new PlanDimensionCoordinator(logger);
        DimensionResult result = coordinator.Execute(viewPlan);

        message = result.Message;

        if (!result.IsSuccess)
        {
            logger.LogWarning(message);
            return Result.Failed;
        }

        return Result.Succeeded;
    }



}
