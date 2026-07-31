using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>
/// Выделяет наружные периметральные элементы и расставляет размеры (периметр + помещения).
/// </summary>
public sealed class AutoDimensiondHandler(ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument uidoc = commandData.Application.ActiveUIDocument;

        View? view = uidoc.ActiveView;

        message = $"ActiveView: {view.ViewType}.";

        if (view is ViewPlan viewPlan && viewPlan.ViewType == ViewType.FloorPlan && viewPlan.GenLevel != null)
        {
            message = $"ActiveView: {viewPlan.ViewType}, Level: {viewPlan.GenLevel.Name}.";

            LogManager.Initialize(uidoc.Document.Title, "DIM");

            // UseDebugLines=true — DetailLine вместо NewDimension (placement-дебаг).
            var coordinator = new PlanDimensionCoordinator(logger, PlanDimensionOptions.Default with { UseDebugLines = true });
            DimensionResult result = coordinator.Execute(viewPlan);

            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            message = result.Message;
            logger.LogWarning(message);
            return Result.Failed;
        }

        logger.LogWarning(message);
        return Result.Failed;
    }



}
