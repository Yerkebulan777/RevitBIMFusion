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
        UIDocument uidoc = commandData.Application.ActiveUIDocument;

        View? view = uidoc.ActiveView;

        if (view is ViewPlan viewPlan)
        {
            LogManager.Initialize(uidoc.Document.PathName, "DIMENSION");

            var coordinator = new PlanDimensionCoordinator(logger);

            if (coordinator.Execute(viewPlan))
            {
                message = string.Empty;
                return Result.Succeeded;
            }
        }

        message = $"Активный вид — {view?.Name}";
        logger.LogWarning(message);
        return Result.Failed;
    }



}
