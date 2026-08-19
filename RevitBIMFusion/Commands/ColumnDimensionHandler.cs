using Autodesk.Revit.UI;
using ColumnDimensionModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>Образмеривает несущие колонны на активном плане: диалог настроек, два ряда размеров на колонну.</summary>
public sealed class ColumnDimensionHandler(ILogger<ColumnDimensionHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is null)
        {
            message = "Нет активного UI-документа.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        LogManager.Initialize(uidoc.Document.Title, "COLDIM");

        var coordinator = new ColumnDimensionCoordinator(logger);
        ColumnDimensionResult result = coordinator.Execute(uidoc);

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
