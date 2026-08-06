using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>
/// Выделяет наружные периметральные элементы и рисует отладочные линии периметра и помещений.
/// </summary>
public sealed class AutoDimensiondHandler(ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument uidoc = commandData.Application.ActiveUIDocument;

        View? view = uidoc.ActiveView;

        if (view is ViewPlan viewPlan)
        {
            if (viewPlan.GenLevel == null)
            {
                message = $"Level: null.";
                logger.LogWarning(message);
                return Result.Failed;
            }

            if (viewPlan.ViewType != ViewType.FloorPlan)
            {
                message = $"ActiveView: {viewPlan.ViewType}.";
                logger.LogWarning(message);
                return Result.Failed;
            }

            if (viewPlan.Discipline != ViewDiscipline.Architectural)
            {
                message = $"Discipline: {viewPlan.Discipline}.";
                logger.LogWarning(message);
                return Result.Failed;
            }

            Parameter orientationParam = viewPlan.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);

            if (!orientationParam.HasValue || orientationParam.AsInteger() != 1)
            {
                message = $"Orientation: Требуется Project North.";
                logger.LogWarning(message);
                return Result.Failed;
            }

            message = $"ActiveView: Floor Plan, Level: {viewPlan.GenLevel.Name}, Discipline: Architectural, Orientation: Project North.";

            LogManager.Initialize(uidoc.Document.Title, "DIM");

            var coordinator = new PlanDimensionCoordinator(logger);
            DimensionResult result = coordinator.Execute(viewPlan);

            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            message = result.Message;
            logger.LogWarning(message);
            return Result.Failed;
        }

        message = $"ActiveView: {view?.ViewType}";
        logger.LogWarning(message);
        return Result.Failed;
    }



}
