using Autodesk.Revit.UI;
using CommonUtils.Logging;
using DimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>
/// Расставляет размеры по наружным граням периметральных стен на активном виде плана.
/// </summary>
public sealed class AutoDimensiondHandler(ILogger<AutoDimensiondHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is null || uidoc.Document is not { IsValidObject: true })
        {
            message = "Нет активного документа.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        if (uidoc.ActiveView is not ViewPlan viewPlan)
        {
            message = $"Активный вид — {uidoc.ActiveView?.Name}. Требуется вид плана.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        // WHY: команда не идёт через WorkerCommandHandler, поэтому лог-файл на задачу нужно
        // проинициализировать явно — иначе записи уходят в общий стартовый RevitBIMFusion.log.
        LogManager.Initialize(uidoc.Document.PathName, "DIMENSION");

        var coordinator = new PlanDimensionCoordinator(logger);
        bool success = coordinator.Execute(viewPlan);

        if (!success)
        {
            message = "Не удалось автоматически проставить размеры.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        message = string.Empty;
        return Result.Succeeded;
    }



}
