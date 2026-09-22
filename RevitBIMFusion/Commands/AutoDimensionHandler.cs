using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using CommonUtils.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;

namespace RevitBIMFusion.Commands;

/// <summary>Авторазмеры или синие линии этапа на активном Floor Plan.</summary>
public class AutoDimensionHandler(AutoDimensionStop _stop) : IApplicationCommandHandler
{
    public AutoDimensionHandler()
        : this(AutoDimensionStop.Full)
    {
    }

    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "ActiveUIDocument: null.";
            return Result.Failed;
        }

        View? view = uidoc.ActiveView;

        if (view is ViewPlan viewPlan)
        {
            if (viewPlan.GenLevel == null)
            {
                message = $"Level: null.";
                return Result.Failed;
            }

            if (viewPlan.ViewType != ViewType.FloorPlan)
            {
                message = $"ActiveView: {viewPlan.ViewType}.";
                return Result.Failed;
            }

            if (viewPlan.Discipline != ViewDiscipline.Architectural)
            {
                message = $"Discipline: {viewPlan.Discipline}.";
                return Result.Failed;
            }

            Parameter orientationParam = viewPlan.get_Parameter(BuiltInParameter.PLAN_VIEW_NORTH);

            if (!orientationParam.HasValue || orientationParam.AsInteger() != 0)
            {
                message = $"Orientation: Требуется Project North.";
                return Result.Failed;
            }

            message = $"Floor Plan Discipline: Architectural, Orientation: Project North.";

            LogManager.Initialize(uidoc.Document.Title, "DIM");
            DimensionResult result = PlanDimensionCoordinator.Execute(uidoc, viewPlan, _stop);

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
            return Result.Failed;
        }

        message = $"ActiveView: {view?.ViewType}";
        return Result.Failed;
    }
}

public sealed class AutoDimensionPerimeterHandler() : AutoDimensionHandler(AutoDimensionStop.Perimeter);

public sealed class AutoDimensionFinishHandler() : AutoDimensionHandler(AutoDimensionStop.Finish);

public sealed class AutoDimensionOffsetHandler() : AutoDimensionHandler(AutoDimensionStop.Offset);

public sealed class AutoDimensionMergeHandler() : AutoDimensionHandler(AutoDimensionStop.Merge);

public sealed class AutoDimensionFilterHandler() : AutoDimensionHandler(AutoDimensionStop.Filter);
