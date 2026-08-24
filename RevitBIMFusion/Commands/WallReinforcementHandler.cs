using Autodesk.Revit.UI;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;
using RevitUtils.Helpers;
using VerticalReinforcementModule.Core;

namespace RevitBIMFusion.Commands;

/// <summary>Армирует выбранную несущую стену на активном виде.</summary>
public sealed class WallReinforcementHandler(ILogger<WallReinforcementHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = ActiveDocumentHelper.GetActiveDocumentOrNull(commandData.Application);

        if (uidoc is null)
        {
            message = "Нет активного UI-документа.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        LogManager.Initialize(uidoc.Document.Title, "WALLREINF");

        var coordinator = new WallReinforcementCoordinator(logger);
        WallReinforcementResult result = coordinator.Execute(uidoc);

        if (result.IsSuccess)
        {
            message = string.Empty;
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
}
