using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using AutoDimensionModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>
/// Выделяет наружные периметральные элементы на активном виде плана.
/// Расстановка размеров временно убрана — см. AutoDimensionModule/AGENTS.md.
/// </summary>
public sealed class AutoDimensiondHandler(ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument uidoc = commandData.Application.ActiveUIDocument;

        View? view = uidoc.ActiveView;

        if (view is not ViewPlan viewPlan)
        {
            message = "Активный вид не является планом этажа.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        LogManager.Initialize(uidoc.Document.PathName, "DIMENSION");

        var coordinator = new PlanDimensionCoordinator(logger);
        DimensionResult result = coordinator.Execute(viewPlan);

        if (result.IsSuccess)
        {
            message = string.Empty;
            return Result.Succeeded;
        }

        message = result.Message;
        logger.LogWarning("Auto-dimension failed: {Reason}", result.Message);
        return Result.Failed;
    }



}
