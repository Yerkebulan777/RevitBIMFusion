using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.Commands;
using ExportModule.Core;
using Microsoft.Extensions.Logging;

namespace ExportModule.Commands;

/// <summary>
/// Базовый класс для хендлеров экспорта одного формата.
/// Каждый конкретный хендлер (PDF/DWG/NWC) наследуется от этого класса
/// и передаёт свой ExportType.
/// </summary>
public abstract class ExportSingleHandler(
    ExportCoordinator coordinator,
    ILogger logger,
    ExportType type) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = string.Empty;
        UIDocument uidoc = context.UiDocument;

        if (uidoc?.Document == null)
        {
            message = "Нет активного документа";
            return Result.Failed;
        }

        Document doc = uidoc.Document;

        if (doc.IsModified && string.IsNullOrEmpty(doc.PathName))
        {
            logger.LogWarning("Export cancelled: document is not saved");
            message = "Документ не сохранен. Экспорт отменён.";
            return Result.Cancelled;
        }

        ExportRequest request = ExportRequest.FromDocument(doc);
        ExportResult result = coordinator.Export(uidoc, type, request);

        if (!result.IsSuccess)
        {
            logger.LogError("Export {ExportType} failed: {Message}", type, result.Message);
            message = result.Message;
            return Result.Failed;
        }

        logger.LogInformation("Export {ExportType} completed in {Duration}", type, result.Duration);
        message = $"Экспорт {type} завершен: {result.OutputPath}";
        return Result.Succeeded;
    }
}
