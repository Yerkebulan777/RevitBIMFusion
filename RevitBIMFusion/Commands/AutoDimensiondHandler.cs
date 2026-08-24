using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

/// <summary>Ставит размеры выбранными типами; для дебага выделяет элементы периметра и скрывает размеры на виде.</summary>
public sealed class AutoDimensiondHandler(ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "ActiveUIDocument: null.";
            logger.LogWarning(message);
            return Result.Failed;
        }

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

            if (!orientationParam.HasValue || orientationParam.AsInteger() != 0)
            {
                message = $"Orientation: Требуется Project North.";
                logger.LogWarning(message);
                return Result.Failed;
            }

            LogManager.Initialize(uidoc.Document.Title, "DIM");

            message = $"Floor Plan Discipline: Architectural, Orientation: Project North.";

            var coordinator = new PlanDimensionCoordinator(logger);
            DimensionResult result = coordinator.Execute(uidoc, viewPlan);

            if (result.IsSuccess)
            {
                return Result.Succeeded;
            }

            if (result.IsCancelled)
            {
                message = "Отменено пользователем.";
                return Result.Cancelled;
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
